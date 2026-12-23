import { Component, input, output, signal } from '@angular/core';
import { McpConnection, McpServer } from './mcp-api';

export interface McpConnectionChange {
  id: string;
  serverId: string;
  authMode: McpConnection['mode'];
  expectedRevision: number;
  clientId?: string;
  secret: string | null;
  enabled: boolean;
}

@Component({
  selector: 'wa-mcp-connection-form',
  template: `
    <form class="confirm-box" autocomplete="off" (submit)="$event.preventDefault(); save(client, secret)">
      <h3>{{ current() ? (revoke() ? 'Revoke connection credential' : 'Replace connection credential') : 'New MCP connection' }}</h3>
      <fieldset [disabled]="busy()">
        @if (!current()) {
          <label>MCP server
            <select #server required (change)="serverId.set(server.value)">
              <option value="">Choose a registered server</option>
              @for (row of servers(); track row.id) { <option [value]="row.id">{{ row.name }}</option> }
            </select>
          </label>
          <label>Authentication mode
            <select #auth (change)="mode.set(auth.value === 'client_credentials' ? 'client_credentials' : 'bearer')">
              <option value="bearer">Bearer</option>
              <option value="client_credentials">Client credentials</option>
            </select>
          </label>
          @if (mode() === 'bearer') {
            <label class="mcp-checkbox"><input type="checkbox" #oauth (change)="pendingOAuth.set(oauth.checked)"> Create a disabled connection for OAuth</label>
          }
        } @else {
          <p class="resource-id">Connection <code>{{ current()?.id }}</code> · Revision {{ current()?.revision }}</p>
        }
        <div [hidden]="activeMode() === 'bearer'">
          <label>Connection client ID
            <input #client autocomplete="off" maxlength="256" [required]="activeMode() === 'client_credentials'">
          </label>
        </div>
        <div [hidden]="!needsSecret()">
          <label>Connection secret
            <input #secret type="password" autocomplete="new-password" maxlength="4096" [required]="needsSecret()">
          </label>
        </div>
        <div class="actions">
          <button class="button primary" type="submit">{{ revoke() ? 'Confirm connection revocation' : 'Save MCP connection' }}</button>
          <button class="button subtle" type="button" (click)="closed.emit()">Cancel</button>
        </div>
      </fieldset>
    </form>
  `,
})
export class McpConnectionForm {
  readonly servers = input.required<McpServer[]>();
  readonly current = input<McpConnection>();
  readonly revoke = input(false);
  readonly busy = input.required<boolean>();
  readonly closed = output<void>();
  readonly changed = output<McpConnectionChange>();
  protected readonly serverId = signal('');
  protected readonly mode = signal<'bearer' | 'client_credentials'>('bearer');
  protected readonly pendingOAuth = signal(false);
  private readonly id = crypto.randomUUID();

  protected activeMode(): McpConnection['mode'] { return this.current()?.mode ?? this.mode(); }

  protected needsSecret(): boolean {
    return !this.revoke() && (!!this.current() || this.mode() !== 'bearer' || !this.pendingOAuth());
  }

  protected save(client: HTMLInputElement, secret: HTMLInputElement): void {
    const current = this.current();
    const serverId = current?.serverId ?? this.serverId();
    if (!serverId || this.busy()) return;
    const authMode = this.activeMode();
    const enabled = this.needsSecret();
    this.changed.emit({
      id: current?.id ?? this.id,
      serverId, authMode, expectedRevision: current?.revision ?? 0, enabled,
      ...(authMode === 'bearer' ? {} : { clientId: client.value || undefined }),
      secret: enabled ? secret.value : null,
    });
    secret.value = '';
    client.value = '';
  }
}
