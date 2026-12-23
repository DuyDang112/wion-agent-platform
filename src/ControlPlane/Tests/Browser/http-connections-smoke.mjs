import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { api, heading } from './console-smoke-client.mjs';

const origin = 'http://connector-demo:8080';
const schema = JSON.stringify({ type: 'object', properties: {}, additionalProperties: false });

export async function exerciseHttpConnections({ page, adminToken, projectApi, nextStep, reload, signInReader }) {
  const context = page.context();
  const list = projectApi + '/connections';
  const name = `console-http-${randomUUID().slice(0, 8)}`;
  const operation = {
    name: 'orders.lookup', version: 1, method: 'GET', pathTemplate: '/orders',
    requiredPathParameters: [], queryParameters: [], inputSchema: schema, outputSchema: schema,
    readOnly: true, timeoutSeconds: 5,
  };
  const yaml = `apiVersion: wionagent.io/connection/v1
kind: http
name: ${name}
version: 1
origin: ${origin}
authentication:
  type: bearer
  credentialRef: console-fixture
operations: []
`;

  nextStep('import a declaration and publish the first HTTP connection version');
  await page.getByRole('link', { name: 'HTTP Connections', exact: true }).click();
  await heading(page, 'HTTP Connections');
  await page.getByText('No HTTP connections in this project.').waitFor();
  await page.getByRole('button', { name: 'New connection version' }).click();
  await page.getByText('Import connection YAML', { exact: true }).click();
  await page.getByLabel('Connection YAML').fill(yaml);
  const imported = await command(page, 'Import YAML', 'POST', list + '/import-yaml', 200);
  const definition = await imported.json();
  await page.waitForFunction(() => document.querySelector('wa-http-connection-editor textarea')?.value === '');
  await page.getByLabel('Connection definition (JSON)').fill(JSON.stringify({ ...definition, origin: 'https://unapproved.invalid' }));
  await command(page, 'Publish connection', 'POST', list, 403);
  await page.getByRole('alert').getByText('Use an HTTP origin approved by your operator.').waitFor();
  await page.getByLabel('Connection definition (JSON)').fill(JSON.stringify(definition));
  const published = await (await command(page, 'Publish connection', 'POST', list, 200)).json();
  const path = list + '/' + published.connectionId;
  await heading(page, name);
  await page.getByRole('main').getByRole('link', { name: 'HTTP Connections', exact: true }).click();
  await page.getByRole('link', { name, exact: true }).click();
  await page.getByRole('option', { name: `${name}@1` }).waitFor({ state: 'attached' });

  nextStep('publish an operation against the selected HTTP connection version');
  await choose(page, published.connectionVersionId);
  await page.getByRole('button', { name: 'New operation version' }).click();
  await page.getByLabel('Operation definition (JSON)').fill(JSON.stringify(operation));
  const operationPin = await (await command(page, 'Publish operation', 'POST', path + '/operations/publish', 200)).json();
  await page.getByRole('rowheader', { name: 'orders.lookup@1' }).waitFor();
  nextStep('recover both HTTP connection version choices after reloading');
  const second = await api(context, adminToken, 'POST', list, 200, { ...definition, version: 2 });
  await reload(page, '/console' + path.slice(3));
  await heading(page, name);
  await choose(page, second.connectionVersionId);
  await page.getByText('No published operations on this page.').waitFor();
  await choose(page, published.connectionVersionId);
  const row = page.getByRole('row', { name: /orders\.lookup@1/ });
  await row.getByText(operationPin.versionId, { exact: true }).waitFor();
  await row.getByText(operationPin.digest, { exact: true }).waitFor();

  nextStep('rotate the credential on the older version and verify redaction after reload');
  const secret = 'console-fixture-' + randomUUID();
  await page.getByRole('button', { name: 'Set credential' }).click();
  await page.getByLabel('Bearer token').fill(secret);
  const credential = await command(page, 'Save credential', 'PUT', path + '/credential', 200);
  assert.equal(credential.request().postDataJSON().connectionVersionId, published.connectionVersionId);
  assert.equal(credential.request().postDataJSON().expectedRevision, 1);
  assert.equal((await credential.text()).includes(secret), false);
  await page.getByText('Credential saved.', { exact: true }).waitFor();
  await reload(page, '/console' + path.slice(3));
  const metadata = page.getByRole('region', { name: 'Connection metadata' });
  await metadata.getByText(/Credential stored for version ID/).waitFor();
  const saved = await api(context, adminToken, 'GET', path + '/versions', 200);
  assert.equal(saved.credentialVersionId, published.connectionVersionId);
  assert.equal(saved.connection.revision, 2);
  assert.equal(JSON.stringify(saved).includes(secret), false);
  assert.equal(await page.evaluate(value => {
    const storage = JSON.stringify([localStorage, sessionStorage]);
    return storage.includes(value) || document.body.innerText.includes(value) ||
      Array.from(document.querySelectorAll('input')).some(input => input.value === value);
  }, secret), false);

  if (signInReader) {
    nextStep('read pinned HTTP connection metadata through an OIDC reader deep link');
    const reader = await signInReader(path);
    try {
      await heading(reader.page, name);
      await choose(reader.page, published.connectionVersionId);
      await reader.page.getByRole('rowheader', { name: 'orders.lookup@1' }).waitFor();
      assert.equal(await reader.page.getByRole('region', { name: 'Connection administration' }).count(), 0);
      assert.equal(await reader.page.getByRole('button', { name: 'New operation version' }).count(), 0);
      await api(reader.page.context(), reader.token, 'PUT', path + '/state', 403, { expectedRevision: 2, enabled: false });
    } finally {
      await reader.page.context().close();
      await reader.setRole(null);
    }
  }

  nextStep('handle a stale HTTP connection revision and enable from refreshed metadata');
  await page.getByRole('button', { name: 'Disable connection' }).click();
  await api(context, adminToken, 'PUT', path + '/state', 200, { expectedRevision: 2, enabled: false });
  await command(page, 'Confirm disable', 'PUT', path + '/state', 409);
  await page.getByRole('alert').getByText(/The connection revision changed/).waitFor();
  await metadata.getByText('Disabled · Revision 3', { exact: true }).waitFor();
  await page.getByRole('button', { name: 'Enable connection' }).click();
  await command(page, 'Confirm enable', 'PUT', path + '/state', 200);
  await metadata.getByText('Enabled · Revision 4', { exact: true }).waitFor();

  nextStep('revoke the bound older credential while the newer version is selected');
  await choose(page, second.connectionVersionId);
  await page.getByRole('button', { name: 'Revoke credential' }).click();
  const revoked = await command(page, 'Confirm revoke', 'PUT', path + '/credential', 200);
  assert.deepEqual(revoked.request().postDataJSON(), {
    connectionVersionId: published.connectionVersionId, expectedRevision: 4, secret: null,
  });
  await metadata.getByText('No stored credential', { exact: true }).waitFor();
  const after = await api(context, adminToken, 'GET', path + '/versions', 200);
  assert.equal(after.credentialVersionId, null);
  assert.equal(after.connection.revision, 5);
  assert.deepEqual(after.versions, saved.versions);
}

async function choose(page, versionId) {
  await page.getByRole('combobox', { name: 'Connection version', exact: true }).selectOption(versionId);
}

async function command(page, button, method, path, status) {
  const response = page.waitForResponse(reply => new URL(reply.url()).pathname === path && reply.request().method() === method);
  await page.getByRole('button', { name: button, exact: true }).click();
  const result = await response;
  assert.equal(result.status(), status, `${method} ${path} returned an unexpected status`);
  return result;
}
