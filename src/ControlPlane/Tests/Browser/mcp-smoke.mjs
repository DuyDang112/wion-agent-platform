import assert from 'node:assert/strict';
import { randomBytes, randomUUID } from 'node:crypto';
import { chromium } from './browser.mjs';
import { api, heading } from './console-smoke-client.mjs';

const base = new URL(process.env.WION_CONSOLE_TEST_URL);
assert.equal(base.hostname, '127.0.0.1');
const browser = await chromium.launch({
  ...(process.env.WION_CONSOLE_TEST_BROWSER ? { executablePath: process.env.WION_CONSOLE_TEST_BROWSER } : {}),
});
let step = 'sign in to the ERP test Console';
const errors = [];
try {
  const context = await browser.newContext({ baseURL: base.origin });
  context.on('page', page => {
    page.on('pageerror', () => errors.push('Browser error'));
    page.on('console', message => {
      if (/content security policy/i.test(message.text())) errors.push('Content Security Policy violation');
    });
  });
  const page = await context.newPage();
  const token = await signIn(page);
  const org = randomUUID();
  const project = randomUUID();
  const orgApi = `/v1/organizations/${org}`;
  const projectApi = `${orgApi}/projects/${project}`;
  const root = projectApi + '/mcp';
  await api(context, token, 'POST', '/v1/organizations', 201, { id: org, name: 'ERP Console test', budgetUsd: 10 });
  await api(context, token, 'POST', orgApi + '/projects', 201, { id: project, name: 'MCP Console test', budgetUsd: 5 });
  const clientId = 'erp-console-' + project;
  const client = await api(context, token, 'POST', '/v1/identity/clients', 200, {
    clientId, organizationId: org, projectId: project, scope: 'mcp_erp_read', audience: 'wionagent-erp',
  });
  await page.getByRole('button', { name: 'Refresh workspace' }).click();
  await page.locator(`a[href="/console${orgApi.slice(3)}"]`).click();
  await page.locator(`a[href="/console${projectApi.slice(3)}"]`).click();
  await page.getByRole('link', { name: 'MCP registry', exact: true }).click();
  await heading(page, 'MCP registry');

  step = 'register a trusted ERP server and save a redacted connection';
  await page.getByRole('button', { name: 'Register MCP server' }).click();
  await page.getByLabel('Server name').fill('Protected ERP');
  await page.getByLabel('MCP endpoint').fill('http://erp-demo:8080/mcp');
  await page.getByLabel('Token endpoint').fill('http://identity-api:8080/connect/token');
  await page.getByLabel('Audience').fill('wionagent-erp');
  await page.getByLabel('Scopes', { exact: true }).fill('mcp_erp_read');
  const created = await command(page, 'Save MCP server', 'POST', root + '/servers', 204);
  const serverId = created.request().postDataJSON().id;
  await page.getByRole('button', { name: 'New MCP connection' }).click();
  await page.getByRole('combobox', { name: 'MCP server', exact: true }).selectOption(serverId);
  await page.getByRole('combobox', { name: 'Authentication mode', exact: true }).selectOption('client_credentials');
  await page.getByLabel('Connection client ID').fill(clientId);
  await page.getByLabel('Connection secret', { exact: true }).fill(client.secret);
  await page.getByRole('button', { name: 'Save MCP connection' }).click();
  await page.getByText('MCP connection saved.', { exact: true }).waitFor();
  const [connection] = await api(context, token, 'GET', root + '/connections', 200);
  assert.equal(connection.revision, 1);
  assert.equal(JSON.stringify(connection).includes(client.secret), false);

  step = 'review ERP schemas and sync two distinct published versions';
  const connectionPath = root + '/connections/' + connection.id;
  await page.getByRole('button', { name: 'Review discovery' }).click();
  await syncTool(page, connectionPath, 1);
  await syncTool(page, connectionPath, 2);
  let versions = await api(context, token, 'GET', root + '/tools', 200);
  const first = versions.find(row => row.reference === 'console-erp@1');
  const second = versions.find(row => row.reference === 'console-erp@2');
  assert.notEqual(first.capabilityVersionId, second.capabilityVersionId);
  assert.equal(first.enabled, false);

  step = 'resolve stale grant CAS and revoke only the selected version';
  const permissions = root + '/tools/' + second.id + '/permission';
  const row = page.getByRole('region', { name: 'Published MCP tools' }).getByRole('listitem').filter({ hasText: 'console-erp@2' });
  await row.getByRole('button', { name: 'Grant MCP tool' }).click();
  await api(context, token, 'PUT', permissions, 204, { expectedRevision: 0, enabled: false });
  await command(page, 'Confirm MCP grant', 'PUT', permissions, 409);
  await row.getByText(/Disabled · Revision 1/).waitFor();
  await row.getByRole('button', { name: 'Grant MCP tool' }).click();
  await command(page, 'Confirm MCP grant', 'PUT', permissions, 204);
  await row.getByText(/Granted · Revision 2/).waitFor();
  await row.getByRole('button', { name: 'Revoke MCP grant' }).click();
  await command(page, 'Confirm revoke MCP grant', 'PUT', permissions, 204);
  await row.getByText(/Disabled · Revision 3/).waitFor();
  versions = await api(context, token, 'GET', root + '/tools', 200);
  assert.deepEqual(versions.find(item => item.id === first.id), first);

  step = 'hand off a synthetic OAuth callback, clean the URL, and refresh after a lost response';
  await exerciseCallback(page, root);
  assert.deepEqual(errors, []);
  console.log('MCP browser smoke passed: protected ERP discovery, exact grants, and synthetic OAuth callback.');
} catch (error) {
  console.error(`MCP browser smoke failed during ${step} (${error.name}).`);
  const location = error.stack?.match(/mcp-smoke\.mjs:\d+:\d+/)?.[0];
  if (location) console.error(location);
  process.exitCode = 1;
} finally {
  await browser.close();
}

async function signIn(page) {
  await page.goto('/console/');
  await page.getByRole('button', { name: 'Continue to sign in' }).click();
  await page.getByLabel('Username', { exact: true }).fill(process.env.WION_IDENTITY_SEED_USERNAME ?? 'admin');
  await page.getByLabel('Password', { exact: true }).fill(process.env.WION_IDENTITY_SEED_PASSWORD);
  const access = page.waitForResponse(response => new URL(response.url()).pathname === '/v1/access' && response.ok());
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await heading(page, 'Workspaces');
  return (await access).request().headerValue('authorization');
}

async function syncTool(page, path, version) {
  const panel = page.getByRole('region', { name: 'MCP discovery' });
  await command(page, 'Discover tools', 'POST', path + '/discover', 200);
  await panel.getByRole('button', { name: 'Review lookup_order', exact: true }).click();
  await panel.getByText('Discovered output schema', { exact: true }).waitFor();
  await panel.getByLabel('Published tool name').fill('console-erp');
  await panel.getByLabel('Tool version').fill(String(version));
  await panel.getByRole('checkbox', { name: /I reviewed both schemas/ }).check();
  const sync = await command(page, 'Sync tool version', 'POST', path + '/sync-tool', 204);
  const body = sync.request().postDataJSON();
  assert.equal(body.confirmReadOnly, true);
  assert.equal(body.expectedConnectionRevision, 1);
  assert.ok(body.expectedInputSchema && body.expectedOutputSchema);
  await panel.getByText(`Published console-erp@${version}. Grant its permission in Published tools.`, { exact: true }).waitFor();
}

async function command(page, button, method, path, status) {
  const response = page.waitForResponse(reply => new URL(reply.url()).pathname === path && reply.request().method() === method);
  await page.getByRole('button', { name: button, exact: true }).click();
  const reply = await response;
  assert.equal(reply.status(), status);
  return reply;
}

async function exerciseCallback(page, root) {
  const context = page.context();
  const redirect = base.origin + '/console/mcp/callback';
  const authorize = 'https://provider.invalid/authorize';
  const state = randomBytes(32).toString('base64url');
  const code = 'synthetic-callback-code';
  const connection = { id: randomUUID(), serverId: randomUUID(), mode: 'bearer', enabled: false, revision: 1, expiresAt: null };
  const server = {
    id: connection.serverId, name: 'Synthetic OAuth', kind: 'external', endpoint: 'https://provider.invalid/mcp',
    tokenEndpoint: 'https://provider.invalid/token', authorizationEndpoint: authorize, redirectUri: redirect,
    scopes: 'read', audience: 'synthetic',
  };
  let calls = 0;
  for (const [path, fixture] of [['/servers', server], ['/connections', connection]]) {
    await context.route(base.origin + root + path, async route => {
      const response = await route.fetch();
      await route.fulfill({ response, json: [...await response.json(), fixture] });
    });
  }
  await context.route(base.origin + root + '/oauth/begin', async route => {
    const payload = route.request().postDataJSON();
    assert.equal(payload.connectionId, connection.id);
    assert.equal(payload.expectedRevision, 1);
    assert.equal(payload.clientId, 'browser-fixture');
    const url = new URL(authorize);
    url.searchParams.set('state', state);
    url.searchParams.set('redirect_uri', redirect);
    await route.fulfill({ json: { authorizationUrl: url.href, expiresIn: 300 } });
  });
  await context.route(base.origin + root + '/oauth/complete', async route => {
    const payload = route.request().postDataJSON();
    assert.equal(payload.state === state && payload.code === code, true);
    calls++;
    connection.enabled = true;
    connection.revision = 2;
    await route.abort('failed');
  });
  await context.route(`${authorize}**`, route => {
    const callback = new URL(redirect);
    callback.searchParams.set('state', state);
    callback.searchParams.set('code', code);
    return route.fulfill({ status: 302, headers: { location: callback.href } });
  });
  await page.getByRole('button', { name: 'Refresh MCP registry' }).click();
  await page.getByRole('button', { name: 'Authorize with OAuth' }).click();
  await page.getByLabel('OAuth client ID', { exact: true }).fill('browser-fixture');
  await page.getByRole('button', { name: 'Prepare authorization' }).click();
  const popupPromise = context.waitForEvent('page');
  await page.getByRole('button', { name: 'Open authorization window' }).click();
  const popup = await popupPromise;
  await heading(popup, 'MCP authorization');
  assert.equal(popup.url(), redirect);
  assert.equal(await popup.evaluate(() => window.opener === null), true);
  await page.getByText(/Authorization could not be confirmed/).waitFor();
  await page.getByRole('listitem').filter({ hasText: 'Synthetic OAuth' }).getByText(/Enabled · Revision 2/).waitFor();
  const replay = new URL(redirect);
  replay.searchParams.set('state', state);
  replay.searchParams.set('code', code);
  await popup.goto(replay.href);
  await heading(popup, 'MCP authorization');
  assert.equal(popup.url(), redirect);
  assert.equal(calls, 1);
  assert.equal(await page.evaluate(([one, two]) => {
    return [sessionStorage, localStorage].some(storage =>
      Object.entries(storage).some(([key, value]) => key.includes(one) || value.includes(one) || value.includes(two)));
  }, [state, code]), false);
  await popup.close();
}
