import { DatePipe } from '@angular/common';
import { Component, computed, DestroyRef, effect, inject, input, signal, untracked } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { firstValueFrom, forkJoin, Observable, startWith, switchMap, timeout } from 'rxjs';
import { requestState } from '../../core/http/request-state';
import { injectProjectRoute, ProjectRoute } from '../../core/workspace/project-route';
import { StatusPanel } from '../../shared/ui/status-panel';
import { McpApi, McpConnection, mcpProblem, McpServer, McpTool } from './mcp-api';
import { McpConnectionChange, McpConnectionForm } from './mcp-connection-form';
import { mcpCallbackPath } from './mcp-oauth-channel';
import { McpOAuthConnect } from './mcp-oauth-connect';
import { McpToolDiscovery } from './mcp-tool-discovery';

@Component({
  selector: 'wa-mcp-registry',
  imports: [DatePipe, McpConnectionForm, McpOAuthConnect, McpToolDiscovery, StatusPanel],
  templateUrl: './mcp-registry.html',
})
export class McpRegistry {
  readonly project = input.required<ProjectRoute>();
  private readonly destroy = inject(DestroyRef);
  private readonly api = inject(McpApi);
  private readonly root = computed(() => this.project().api);
  private readonly attempts = signal(0);
  private readonly query = computed(() => ({ root: this.root(), attempt: this.attempts() }));
  private serverId = crypto.randomUUID();
  protected readonly serverForm = signal(false);
  protected readonly connectionForm = signal<{ current?: McpConnection; revoke: boolean } | null>(null);
  protected readonly oauth = signal<{ server: McpServer; connection: McpConnection } | null>(null);
  protected readonly discovery = signal<McpConnection | null>(null);
  protected readonly grant = signal<McpTool | null>(null);
  protected readonly busy = signal(false);
  protected readonly message = signal('');
  protected readonly error = signal('');
  protected readonly callback = location.origin + mcpCallbackPath;
  protected readonly state = toSignal(toObservable(this.query).pipe(switchMap(({ root }) => requestState(forkJoin({
    servers: this.api.servers(root), connections: this.api.connections(root), tools: this.api.tools(root),
  }).pipe(timeout(15_000))).pipe(startWith({ status: 'loading' } as const)))), { initialValue: { status: 'loading' } });
  protected readonly tools = computed(() => {
    const state = this.state();
    return state.status === 'ready' ? state.value.tools : [];
  });

  protected reload(): void { this.attempts.update(value => value + 1); }

  protected serverFor(servers: McpServer[], id: string): McpServer | undefined {
    return servers.find(server => server.id === id);
  }

  protected oauthEligible(server: McpServer, connection: McpConnection): boolean {
    return connection.mode === 'bearer' && server.kind === 'external' && !!server.authorizationEndpoint &&
      !!server.tokenEndpoint && server.redirectUri === this.callback;
  }

  constructor() {
    effect(() => {
      const view = this.state();
      const target = untracked(this.oauth);
      if (view.status !== 'ready' || !target) return;
      const connection = view.value.connections.find(row => row.id === target.connection.id);
      if (connection) this.oauth.set({ server: target.server, connection });
    });
  }

  protected registerServer(kind: string, name: string, endpoint: string, tokenEndpoint: string,
    audience: string, scopes: string, authorizationEndpoint: string, redirectUri: string): void {
    if (kind !== 'internal' && kind !== 'external') return;
    void this.write(this.api.registerServer(this.root(), {
      id: this.serverId, kind, name: name.trim(), endpoint: endpoint.trim(), tokenEndpoint: tokenEndpoint.trim(),
      audience: audience.trim(), scopes: scopes.trim(), authorizationEndpoint: authorizationEndpoint.trim(),
      redirectUri: redirectUri.trim(),
    }), 'MCP server registered.', () => {
      this.serverForm.set(false);
      this.serverId = crypto.randomUUID();
    });
  }

  protected changeConnection(change: McpConnectionChange): void {
    const { id, ...body } = change;
    this.connectionForm.set(null);
    this.oauth.set(null);
    this.discovery.set(null);
    void this.write(this.api.setConnection(this.root(), id, body),
      body.enabled || body.expectedRevision === 0 ? 'MCP connection saved.' : 'MCP connection credential revoked.');
  }

  protected confirmGrant(): void {
    const tool = this.grant();
    if (!tool) return;
    this.grant.set(null);
    void this.write(this.api.permission(this.root(), tool),
      `Permission ${tool.enabled ? 'revoked' : 'granted'} for ${tool.reference}.`);
  }

  private async write(request: Observable<void>, success: string, after?: () => void): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.message.set('');
    try {
      await firstValueFrom(request.pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
      if (!this.destroy.destroyed) {
        this.message.set(success);
        after?.();
      }
    } catch (error) {
      if (!this.destroy.destroyed) {
        this.error.set(mcpProblem(error, 'The change could not be confirmed. Review the registry before trying again.'));
      }
    } finally {
      this.busy.set(false);
      if (!this.destroy.destroyed) this.reload();
    }
  }
}

@Component({
  imports: [McpRegistry, StatusPanel],
  template: `
    @if (route.project(); as project) {
      @if (project.access.admin) {
        @for (key of [project.api]; track key) { <wa-mcp-registry [project]="project" /> }
      } @else { <wa-status-panel reason="denied" (retry)="route.refreshAccess()" /> }
    }
  `,
})
export class McpPage {
  protected readonly route = injectProjectRoute();
}
