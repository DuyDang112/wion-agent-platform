import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { api, heading } from './console-smoke-client.mjs';

const catalog = '/v1/platform/model-versions';
const organizationModels = 'Organization model entitlements';
const projectModels = 'Project model entitlements';
const providerPage = 'Organization providers';

export async function configureModelCatalog({ page, adminToken, orgApi, projectApi, nextStep }) {
  const client = page.context();
  nextStep('register and toggle an immutable model and price version');
  await openSection(page, 'Model catalog');
  await page.getByRole('button', { name: 'Register model version' }).click();
  await page.getByLabel('Input USD per token', { exact: true }).fill('0.000002');
  await page.getByLabel('Output USD per token', { exact: true }).fill('0.000004');
  await page.getByLabel('Cached input USD per token', { exact: true }).fill('0.000000000001');
  const registration = page.waitForResponse(response => new URL(response.url()).pathname === catalog &&
    response.request().method() === 'POST');
  await page.getByRole('button', { name: 'Register version' }).click();
  const created = await registration;
  assert.equal(created.status(), 200);
  const model = await created.json();
  assert.equal(model.price.cachedInputUsdPerToken, 0.000000000001);
  await page.getByRole('region', { name: 'Registered version' }).getByText(model.model.priceVersionId, { exact: true }).waitFor();
  const platform = modelRow(page, model.id, 'Model versions table');
  await toggle(page, platform, 'Disable version');
  await platform.getByText('Revision 2', { exact: true }).waitFor();
  await toggle(page, platform, 'Enable version');
  await platform.getByText('Revision 3', { exact: true }).waitFor();
  const audit = page.getByRole('region', { name: 'Catalog audit table' }).getByRole('row').filter({ hasText: model.id });
  for (const action of ['registered', 'disabled', 'enabled']) {
    await audit.getByRole('cell', { name: action, exact: true }).waitFor();
  }
  const stored = (await api(client, adminToken, 'GET', `${catalog}?limit=100`, 200)).find(row => row.id === model.id);
  assert.deepEqual(stored.model, model.model);
  assert.deepEqual(stored.price, model.price);

  await openProject(page, orgApi, projectApi);
  nextStep('set, rotate and revoke provider credentials using metadata revisions');
  await openSection(page, providerPage);
  await exerciseProviderCredential(page, adminToken, orgApi);
  nextStep('grant the registered model at organization and project scope');
  await openSection(page, organizationModels);
  const parent = modelRow(page, model.id);
  await parent.getByText('No grant', { exact: true }).waitFor();
  await toggle(page, parent, 'Grant access');
  await parent.getByText('Organization revision 1', { exact: true }).waitFor();
  await openOrganizationProject(page, projectApi);
  await openSection(page, projectModels);
  const child = modelRow(page, model.id);
  await child.getByText('No grant', { exact: true }).waitFor();
  await toggle(page, child, 'Grant access');
  await child.getByText('Project revision 1', { exact: true }).waitFor();
  await child.getByText('Granted', { exact: true }).waitFor();
  await child.getByText('Allowed', { exact: true }).waitFor();

  const openai = (await api(client, adminToken, 'GET', `${catalog}?limit=100`, 200)).find(row => row.model.provider === 'openai');
  await openSection(page, organizationModels);
  await toggle(page, modelRow(page, openai.id), 'Grant access');
  await modelRow(page, openai.id).getByText('Organization revision 1', { exact: true }).waitFor();
  await openOrganizationProject(page, projectApi);
  await openSection(page, projectModels);
  const real = modelRow(page, openai.id);
  await toggle(page, real, 'Grant access');
  await real.getByText('Granted', { exact: true }).waitFor();
  await real.getByText('Blocked', { exact: true }).waitFor();
  const example = await api(client, adminToken, 'GET', `${projectApi}/catalog/examples/order-agent-collaboration`, 200);
  await api(client, adminToken, 'POST', `${projectApi}/workflows/publish`, 422, {
    ...example, provider: 'openai', modelVersionId: openai.id,
  });
  return model;
}

async function exerciseProviderCredential(page, token, orgApi) {
  const client = page.context();
  const endpoint = `${orgApi}/model-providers`;
  const openai = page.getByRole('listitem').filter({ has: page.getByText('openai', { exact: true }) });
  const key = page.getByLabel('Provider API key', { exact: true });
  await openai.getByRole('button', { name: 'Set credential' }).click();
  await key.fill(`synthetic-${randomUUID()}`);
  await openSection(page, organizationModels);
  await openSection(page, providerPage);
  assert.equal(await key.count(), 0);

  await openai.getByRole('button', { name: 'Set credential' }).click();
  await key.fill(`synthetic-${randomUUID()}`);
  await page.getByRole('button', { name: 'Save credential' }).click();
  await openai.getByText('Enabled · Revision 1', { exact: true }).waitFor();
  await openai.getByText('Credential stored', { exact: true }).waitFor();
  assert.equal(await key.count(), 0);

  await openai.getByRole('button', { name: 'Rotate credential' }).click();
  await api(client, token, 'PUT', `${endpoint}/openai`, 204, {
    expectedRevision: 1, enabled: true, apiKey: `synthetic-${randomUUID()}`,
  });
  await key.fill(`synthetic-${randomUUID()}`);
  await page.getByRole('button', { name: 'Save credential' }).click();
  await page.getByRole('alert').getByText(/provider revision changed/).waitFor();
  await openai.getByText('Enabled · Revision 2', { exact: true }).waitFor();
  assert.equal(await key.count(), 0);

  await openai.getByRole('button', { name: 'Rotate credential' }).click();
  const replacement = `synthetic-${randomUUID()}`;
  await key.fill(replacement);
  await page.getByRole('button', { name: 'Save credential' }).click();
  await openai.getByText('Enabled · Revision 3', { exact: true }).waitFor();
  assert.ok(!(await page.evaluate(secret => JSON.stringify([localStorage, sessionStorage]).includes(secret), replacement)),
    'A provider credential must stay out of browser storage');
  const providers = await api(client, token, 'GET', endpoint, 200);
  const stored = providers.find(row => row.provider === 'openai');
  const metadataFields = ['provider', 'enabled', 'revision', 'hasCredential'];
  assert.ok(
    stored && Object.keys(stored).length === metadataFields.length && metadataFields.every(field => Object.hasOwn(stored, field)),
    'The provider endpoint must return only credential metadata',
  );
  assert.ok(stored.enabled === true && stored.revision === 3 && stored.hasCredential === true,
    'The rotated provider metadata must reflect the committed revision');
  await openai.getByRole('button', { name: 'Revoke provider' }).click();
  await page.getByRole('button', { name: 'Confirm revoke' }).click();
  await openai.getByText('Revoked · Revision 4', { exact: true }).waitFor();
  await openai.getByText('No stored credential', { exact: true }).waitFor();
}

export async function exerciseModelRevocation({ page, adminToken, orgApi, projectApi, model, admission, nextStep }) {
  const client = page.context();
  const runs = `${projectApi}/runs`;
  const run = `${runs}/${admission.runId}`;
  const ledger = `${projectApi}/finops/runs/${admission.runId}/ledger`;
  const before = await api(client, adminToken, 'GET', run, 200);
  const receipt = await api(client, adminToken, 'GET', ledger, 200);
  const steps = await api(client, adminToken, 'GET', `${run}/steps`, 200);
  const tools = await api(client, adminToken, 'GET', `${run}/tools`, 200);
  const deployment = await api(client, adminToken, 'GET', `${projectApi}/deployments/${admission.deploymentId}`, 200);

  nextStep('revoke parent grant and verify fresh denial and durable replay');
  await openSection(page, organizationModels);
  const parent = modelRow(page, model.id);
  await toggle(page, parent, 'Revoke grant');
  await parent.getByText('Organization revision 2', { exact: true }).waitFor();
  await openOrganizationProject(page, projectApi);
  await openSection(page, projectModels);
  const child = modelRow(page, model.id);
  await child.getByText('Denied', { exact: true }).waitFor();
  await child.getByText('Project revision 1', { exact: true }).waitFor();
  assert.equal(await child.getByRole('button', { name: 'Revoke grant', exact: true }).count(), 1);
  assert.equal((await api(client, adminToken, 'GET', `${projectApi}/model-entitlements`, 200))
    .find(row => row.id === model.id).enabled, true);

  const example = await api(client, adminToken, 'GET', `${projectApi}/catalog/examples/order-agent-collaboration`, 200);
  await api(client, adminToken, 'POST', `${projectApi}/workflows/publish`, 422, {
    ...example, provider: 'mock', modelVersionId: model.id,
  });
  const blocked = { ...admission, runId: randomUUID() };
  await api(client, adminToken, 'POST', runs, 403, blocked);
  await api(client, adminToken, 'GET', `${runs}/${blocked.runId}`, 404);
  await api(client, adminToken, 'POST', runs, 202, admission);
  assert.deepEqual(await api(client, adminToken, 'GET', run, 200), before);
  assert.deepEqual(await api(client, adminToken, 'GET', ledger, 200), receipt);
  assert.deepEqual(await api(client, adminToken, 'GET', `${run}/steps`, 200), steps);
  assert.deepEqual(await api(client, adminToken, 'GET', `${run}/tools`, 200), tools);
  assert.deepEqual(await api(client, adminToken, 'GET', `${projectApi}/deployments/${admission.deploymentId}`, 200), deployment);

  await openSection(page, organizationModels);
  await toggle(page, parent, 'Grant access');
  await parent.getByText('Organization revision 3', { exact: true }).waitFor();
  await openOrganizationProject(page, projectApi);
  await openSection(page, projectModels);
  await child.getByText('Granted', { exact: true }).waitFor();
  await child.getByText('Project revision 1', { exact: true }).waitFor();

  nextStep('live organization provider disable denies new admission with grants intact');
  await openSection(page, providerPage);
  const mock = page.getByRole('listitem').filter({ has: page.getByText('mock', { exact: true }) });
  await mock.getByRole('button', { name: 'Revoke provider' }).click();
  await page.getByRole('button', { name: 'Confirm revoke' }).click();
  await mock.getByText(/Revoked · Revision/).waitFor();
  await api(client, adminToken, 'POST', runs, 403, blocked);
  await api(client, adminToken, 'GET', `${runs}/${blocked.runId}`, 404);
  await api(client, adminToken, 'POST', runs, 202, admission);
  await mock.getByRole('button', { name: 'Enable provider' }).click();
  await page.getByRole('button', { name: 'Confirm enable' }).click();
  await mock.getByText(/Enabled · Revision/).waitFor();
}

function modelRow(page, id, table = 'Model entitlements table') {
  return page.getByRole('region', { name: table }).getByRole('row').filter({
    has: page.getByText(id, { exact: true }),
  });
}

async function toggle(page, row, action) {
  await row.getByRole('button', { name: action, exact: true }).click();
  await row.getByRole('button', { name: `Confirm ${action.toLowerCase()}`, exact: true }).click();
}

async function openSection(page, name) {
  await page.getByRole('link', { name, exact: true }).click();
  await heading(page, name);
}

async function openProject(page, orgApi, projectApi) {
  await page.getByRole('navigation', { name: 'Console navigation' }).getByRole('link', { name: 'Workspaces', exact: true }).click();
  await heading(page, 'Workspaces');
  await page.getByRole('main').locator(`a[href="/console${orgApi.slice(3)}"]`).click();
  await openOrganizationProject(page, projectApi);
}

async function openOrganizationProject(page, projectApi) {
  await page.getByRole('link', { name: 'Projects', exact: true }).click();
  await page.getByRole('main').locator(`a[href="/console${projectApi.slice(3)}"]`).click();
}
