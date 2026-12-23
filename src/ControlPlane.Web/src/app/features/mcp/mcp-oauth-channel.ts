export const mcpCallbackPath = '/console/mcp/callback';
const stateFormat = /^[A-Za-z0-9_-]{43}$/;
let pending: McpCallback | null = null;

export type McpCallback = { state: string; code: string } | { state: string; denied: true };

export function validMcpState(state: string | null): state is string {
  return state !== null && stateFormat.test(state);
}

export function mcpCallbackChannel(state: string): BroadcastChannel {
  return new BroadcastChannel(`wion.console.mcp.${state}`);
}

export function captureMcpCallback(): void {
  if (location.pathname !== mcpCallbackPath) return;
  const query = new URLSearchParams(location.search);
  history.replaceState(history.state, '', mcpCallbackPath);
  const [state] = query.getAll('state');
  if (query.getAll('state').length !== 1 || !validMcpState(state ?? null)) return;
  const codes = query.getAll('code');
  const errors = query.getAll('error');
  if (codes.length === 1 && errors.length === 0 && codes[0].length > 0 && codes[0].length <= 4096) {
    pending = { state, code: codes[0] };
  } else if (errors.length === 1 && codes.length === 0) {
    pending = { state, denied: true };
  }
}

export function takeMcpCallback(): McpCallback | null {
  const callback = pending;
  pending = null;
  return callback;
}
