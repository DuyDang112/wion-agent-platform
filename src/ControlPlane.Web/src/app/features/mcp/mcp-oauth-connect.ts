import { Component, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { firstValueFrom, timeout } from 'rxjs';
import { McpApi, McpConnection, mcpProblem, McpServer } from './mcp-api';
import { mcpCallbackChannel, mcpCallbackPath, validMcpState } from './mcp-oauth-channel';

@Component({
  selector: 'wa-mcp-oauth-connect',
  template: `
    <section class="confirm-box" aria-label="MCP OAuth connection">
      <h3>Authorize {{ server().name }}</h3>
      @if (message()) { <p role="status">{{ message() }}</p> }
      @if (error()) { <p class="notice danger" role="alert">{{ error() }}</p> }
      @if (authorization(); as url) {
        <p>Complete the provider sign-in in a separate window. Keep this project tab open.</p>
        <div class="actions">
          <button class="button primary" type="button" (click)="open(url)">Open authorization window</button>
          <button class="button subtle" type="button" (click)="cancel()">Cancel authorization</button>
        </div>
      } @else {
        <form autocomplete="off" (submit)="$event.preventDefault(); begin(client, secret)">
          <fieldset [disabled]="busy() || !metadataReady()">
            <label>OAuth client ID <input #client required maxlength="256" autocomplete="off"></label>
            <label>OAuth client secret (optional) <input #secret type="password" maxlength="1024" autocomplete="new-password"></label>
            <button class="button primary" type="submit">Prepare authorization</button>
          </fieldset>
        </form>
      }
      <button class="button subtle" type="button" [disabled]="busy()" (click)="closed.emit()">Close OAuth form</button>
    </section>
  `,
})
export class McpOAuthConnect {
  readonly root = input.required<string>();
  readonly server = input.required<McpServer>();
  readonly connection = input.required<McpConnection>();
  readonly metadataReady = input.required<boolean>();
  readonly closed = output<void>();
  readonly refresh = output<void>();
  private readonly api = inject(McpApi);
  private readonly destroy = inject(DestroyRef);
  private channel: BroadcastChannel | null = null;
  private expiry: ReturnType<typeof setTimeout> | undefined;
  protected readonly authorization = signal('');
  protected readonly busy = signal(false);
  protected readonly message = signal('');
  protected readonly error = signal('');

  constructor() { this.destroy.onDestroy(() => this.clear()); }

  protected async begin(client: HTMLInputElement, secret: HTMLInputElement): Promise<void> {
    if (this.busy() || !this.metadataReady()) return;
    const clientId = client.value.trim();
    if (!clientId) return;
    const request = this.api.begin(this.root(), this.connection(), clientId, secret.value || null);
    secret.value = '';
    this.message.set('');
    this.error.set('');
    this.busy.set(true);
    try {
      const reply = await firstValueFrom(request.pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
      if (this.destroy.destroyed) return;
      const url = new URL(reply.authorizationUrl);
      const state = url.searchParams.get('state');
      const endpoint = url.origin + url.pathname;
      const redirect = location.origin + mcpCallbackPath;
      if (url.protocol !== 'https:' || url.username || url.password || url.hash ||
          endpoint !== this.server().authorizationEndpoint || this.server().redirectUri !== redirect ||
          url.searchParams.get('redirect_uri') !== redirect || !validMcpState(state) ||
          !Number.isInteger(reply.expiresIn) || reply.expiresIn < 1 || reply.expiresIn > 300) {
        this.error.set('The authorization route does not match this Console callback.');
        return;
      }
      const channel = mcpCallbackChannel(state);
      this.channel = channel;
      channel.onmessage = event => this.receive(event.data, state);
      this.expiry = setTimeout(() => {
        this.clear();
        this.error.set('The authorization expired. Prepare a new authorization.');
        this.refresh.emit();
      }, reply.expiresIn * 1000);
      this.authorization.set(url.href);
    } catch (error) {
      if (!this.destroy.destroyed) {
        this.error.set(mcpProblem(error, 'Could not prepare authorization. Review the connection before trying again.'));
        this.refresh.emit();
      }
    } finally {
      this.busy.set(false);
    }
  }

  protected open(url: string): void {
    window.open(url, '_blank', 'popup,noopener,noreferrer');
  }

  protected cancel(): void {
    this.clear();
    this.message.set('Authorization canceled in this tab.');
  }

  private receive(value: unknown, state: string): void {
    if (!this.channel || typeof value !== 'object' || value === null) return;
    const callback = value as { state?: unknown; code?: unknown; denied?: unknown };
    if (callback.state !== state) return;
    if (callback.denied === true) {
      this.clear();
      this.error.set('Authorization was declined by the provider.');
      this.refresh.emit();
    } else if (typeof callback.code === 'string' && callback.code.length > 0 && callback.code.length <= 4096) {
      this.clear();
      void this.complete(state, callback.code);
    }
  }

  private async complete(state: string, code: string): Promise<void> {
    this.busy.set(true);
    try {
      await firstValueFrom(this.api.complete(this.root(), state, code)
        .pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
      if (!this.destroy.destroyed) this.message.set('Authorization completed. Review the connection metadata.');
    } catch (error) {
      if (!this.destroy.destroyed) {
        this.error.set(mcpProblem(error, 'Authorization could not be confirmed. Review the connection metadata before reconnecting.'));
      }
    } finally {
      this.busy.set(false);
      if (!this.destroy.destroyed) this.refresh.emit();
    }
  }

  private clear(): void {
    clearTimeout(this.expiry);
    this.channel?.close();
    this.channel = null;
    this.authorization.set('');
  }
}
