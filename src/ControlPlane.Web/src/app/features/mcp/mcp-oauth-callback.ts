import { Component, OnInit } from '@angular/core';
import { RouterLink } from '@angular/router';
import { mcpCallbackChannel, takeMcpCallback } from './mcp-oauth-channel';

@Component({
  imports: [RouterLink],
  template: `
    <main class="auth-shell">
      <section class="panel status-panel">
        <h1>MCP authorization</h1>
        <p>Return to the project tab to check the connection status.</p>
        <div class="actions">
          <button type="button" class="button" (click)="close()">Close this window</button>
          <a class="button subtle" routerLink="/">Workspaces</a>
        </div>
      </section>
    </main>
  `,
})
export class McpOAuthCallbackPage implements OnInit {
  ngOnInit(): void {
    const callback = takeMcpCallback();
    if (!callback) return;
    const channel = mcpCallbackChannel(callback.state);
    channel.postMessage(callback);
    channel.close();
  }

  protected close(): void { window.close(); }
}
