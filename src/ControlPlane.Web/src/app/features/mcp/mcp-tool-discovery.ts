import { Component, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { firstValueFrom, timeout } from 'rxjs';
import { parseObject, prettyJson } from '../../shared/json-object';
import { DiscoveredTool, McpApi, McpConnection, mcpProblem, McpTool } from './mcp-api';

@Component({
  selector: 'wa-mcp-tool-discovery',
  templateUrl: './mcp-tool-discovery.html',
})
export class McpToolDiscovery {
  readonly root = input.required<string>();
  readonly connection = input.required<McpConnection>();
  readonly registered = input.required<McpTool[]>();
  readonly close = output<void>();
  readonly refresh = output<void>();
  private readonly api = inject(McpApi);
  private readonly destroy = inject(DestroyRef);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly notice = signal('');
  protected readonly result = signal<{ tools: DiscoveredTool[]; connectionRevision: number } | null>(null);
  protected readonly selected = signal<DiscoveredTool | null>(null);

  protected schema(text: string): string { return prettyJson(parseObject(text)) || text; }

  protected prior(tool: DiscoveredTool): McpTool[] {
    return this.registered().filter(row => row.connectionId === this.connection().id && row.remoteName === tool.name);
  }

  protected drift(tool: DiscoveredTool): boolean {
    return this.prior(tool).some(row => row.inputSchema !== tool.inputSchema || row.outputSchema !== tool.outputSchema);
  }

  protected async discover(): Promise<void> {
    if (this.busy()) return;
    this.result.set(null);
    this.selected.set(null);
    this.notice.set('');
    this.error.set('');
    this.busy.set(true);
    try {
      const result = await firstValueFrom(this.api.discover(this.root(), this.connection().id)
        .pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
      if (!this.destroy.destroyed) this.result.set(result);
    } catch (error) {
      if (!this.destroy.destroyed) {
        this.error.set(mcpProblem(error, 'Discovery could not be confirmed.'));
        this.refresh.emit();
      }
    } finally {
      this.busy.set(false);
    }
  }

  protected async sync(name: string, versionText: string, accepted: boolean): Promise<void> {
    const tool = this.selected();
    const snapshot = this.result();
    const version = Number(versionText);
    if (!accepted || this.busy() || !tool?.outputSchema || !snapshot) return;
    if (!/^[a-z][a-z0-9.-]{0,63}$/.test(name) || !Number.isInteger(version) || version < 1 || version > 2_147_483_647) {
      this.error.set('Enter a valid tool name and positive version.');
      return;
    }

    this.error.set('');
    this.notice.set('');
    this.busy.set(true);
    try {
      await firstValueFrom(this.api.sync(this.root(), this.connection().id, {
        id: crypto.randomUUID(), name, version, remoteName: tool.name,
        expectedConnectionRevision: snapshot.connectionRevision, confirmReadOnly: true,
        expectedInputSchema: tool.inputSchema, expectedOutputSchema: tool.outputSchema,
      }).pipe(timeout(18_000), takeUntilDestroyed(this.destroy)));
      if (!this.destroy.destroyed) this.notice.set(`Published ${name}@${version}. Grant its permission in Published tools.`);
    } catch (error) {
      if (!this.destroy.destroyed) {
        this.error.set(mcpProblem(error, 'Sync could not be confirmed. Review published tools before trying again.'));
      }
    } finally {
      this.busy.set(false);
      if (!this.destroy.destroyed) {
        this.result.set(null);
        this.selected.set(null);
        this.refresh.emit();
      }
    }
  }
}
