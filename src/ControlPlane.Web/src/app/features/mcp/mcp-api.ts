import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { httpStatus, problemCode } from '../../core/http/command-problem';

export interface McpServer {
  id: string;
  name: string;
  kind: 'internal' | 'external';
  endpoint: string;
  tokenEndpoint: string;
  audience: string;
  scopes: string;
  authorizationEndpoint: string;
  redirectUri: string;
}

export interface McpConnection {
  id: string;
  serverId: string;
  mode: 'bearer' | 'client_credentials' | 'token_exchange';
  enabled: boolean;
  revision: number;
  expiresAt: string | null;
}

export interface McpTool {
  id: string;
  connectionId: string;
  capabilityVersionId: string;
  reference: string;
  remoteName: string;
  description: string;
  inputSchema: string;
  outputSchema: string;
  enabled: boolean;
  revision: number;
}

export interface DiscoveredTool {
  name: string;
  description: string | null;
  inputSchema: string;
  outputSchema: string | null;
}

interface ConnectionWrite {
  serverId: string;
  authMode: McpConnection['mode'];
  enabled: boolean;
  expectedRevision: number;
  clientId?: string;
  secret: string | null;
}

interface ToolSync {
  id: string;
  name: string;
  version: number;
  remoteName: string;
  expectedConnectionRevision: number;
  confirmReadOnly: true;
  expectedInputSchema: string;
  expectedOutputSchema: string;
}

export interface McpAuthorization {
  authorizationUrl: string;
  expiresIn: number;
}

export function mcpProblem(error: unknown, fallback: string): string {
  switch (problemCode(error)) {
    case 'mcp_schema_changed': return 'The remote schema changed. Run discovery again and review both schemas.';
    case 'mcp_discovery_unavailable': return 'Discovery failed. Check the connection metadata and configured MCP route.';
    case 'oauth_state_invalid': return 'The authorization expired or was already used. Start a new authorization if needed.';
    case 'oauth_exchange_failed_reconnect': return 'The provider did not complete the exchange. Review connection metadata and reconnect if needed.';
  }
  switch (httpStatus(error)) {
    case 403: return 'The server denied MCP administration for this project.';
    case 409: return 'The revision changed or the resource already exists. Review the refreshed metadata.';
    case 422: return 'The server rejected the request. Check the declared fields and operator-approved route.';
    default: return fallback;
  }
}

@Injectable({ providedIn: 'root' })
export class McpApi {
  private readonly http = inject(HttpClient);

  servers(root: string) { return this.http.get<McpServer[]>(root + '/mcp/servers'); }
  connections(root: string) { return this.http.get<McpConnection[]>(root + '/mcp/connections'); }
  tools(root: string) { return this.http.get<McpTool[]>(root + '/mcp/tools'); }

  registerServer(root: string, body: McpServer) {
    return this.http.post<void>(root + '/mcp/servers', {
      id: body.id, name: body.name, kind: body.kind, endpoint: body.endpoint,
      tokenEndpoint: body.tokenEndpoint || null, audience: body.audience || null, scopes: body.scopes || null,
      authorizationEndpoint: body.authorizationEndpoint || null, redirectUri: body.redirectUri || null,
    });
  }

  setConnection(root: string, id: string, body: ConnectionWrite) {
    return this.http.put<void>(`${root}/mcp/connections/${id}`, body);
  }

  discover(root: string, id: string) {
    return this.http.post<{ connectionRevision: number; tools: DiscoveredTool[] }>(`${root}/mcp/connections/${id}/discover`, null);
  }

  sync(root: string, id: string, body: ToolSync) {
    return this.http.post<void>(`${root}/mcp/connections/${id}/sync-tool`, body);
  }

  permission(root: string, tool: McpTool) {
    return this.http.put<void>(`${root}/mcp/tools/${tool.id}/permission`, {
      expectedRevision: tool.revision, enabled: !tool.enabled,
    });
  }

  begin(root: string, connection: McpConnection, clientId: string, clientSecret: string | null) {
    return this.http.post<McpAuthorization>(root + '/mcp/oauth/begin', {
      connectionId: connection.id, expectedRevision: connection.revision, clientId, clientSecret,
    });
  }

  complete(root: string, state: string, code: string) {
    return this.http.post<void>(root + '/mcp/oauth/complete', { state, code });
  }
}
