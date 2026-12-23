import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { api, heading } from './console-smoke-client.mjs';

export async function exerciseKnowledgeAccess({ admin, adminToken, projectApi, deploymentId, signInReader, nextStep }) {
  nextStep('read knowledge metadata and revoke exactly one document version with publish permission');
  const detailPath = `${projectApi}/deployments/${deploymentId}`;
  const path = `${detailPath}/knowledge`;
  const before = await api(admin, adminToken, 'GET', detailPath, 200);
  const [document, ...other] = await api(admin, adminToken, 'GET', path, 200);
  assert.equal(document.enabled, true);
  const versionPath = `${projectApi}/catalog/versions/${document.documentVersion}`;
  const metadataReader = await signInReader(versionPath);
  try {
    const metadata = metadataReader.page.getByRole('region', { name: 'Version metadata' });
    await metadata.getByText(document.digest, { exact: true }).waitFor();
    assert.equal(await metadata.locator('pre').count(), 0);
  } finally {
    await metadataReader.page.context().close();
  }

  const { page, token, setRole } = await signInReader(detailPath);
  try {
    const panel = page.getByRole('region', { name: 'Knowledge Access', exact: true });
    const row = panel.getByRole('listitem').filter({ hasText: document.documentVersion });
    await row.getByText('Enabled', { exact: true }).waitFor();
    await row.getByText(`Digest ${document.digest}`, { exact: true }).waitFor();
    assert.equal(await panel.locator('pre').count(), 0);
    assert.equal(await row.getByRole('button', { name: 'Revoke document access' }).count(), 0);
    const revokePath = `${path}/${document.documentVersion}/revoke`;
    await api(page.context(), token, 'POST', revokePath, 403);

    await setRole('publisher');
    await page.getByRole('button', { name: 'Refresh workspace' }).click();
    await row.getByRole('button', { name: 'Revoke document access' }).click();
    await row.getByRole('button', { name: 'Confirm knowledge revoke' }).click();
    await row.getByText('Revoked', { exact: true }).waitFor();
    const after = await api(page.context(), token, 'GET', path, 200);
    assert.deepEqual(after.find(item => item.documentVersion === document.documentVersion), { ...document, enabled: false });
    assert.deepEqual(after.filter(item => item.documentVersion !== document.documentVersion), other);
    const deployed = await api(page.context(), token, 'GET', detailPath, 200);
    assert.deepEqual(deployed.deployment, before.deployment);

    nextStep('verify the revoked document stops the grounded run before a model call');
    await setRole('operator');
    await page.getByRole('button', { name: 'Refresh workspace' }).click();
    const admission = page.getByRole('region', { name: 'Run admission', exact: true });
    await admission.getByLabel(/^orderId/).fill('ORD-1001');
    await admission.getByRole('button', { name: 'Start run', exact: true }).click();
    await heading(page, 'Run details');
    await page.locator('wa-run-status-badge').getByText('Failed', { exact: true }).waitFor({ timeout: 80_000 });
    const run = `${projectApi}/runs/${new URL(page.url()).pathname.split('/').at(-1)}`;
    assert.equal((await api(page.context(), token, 'GET', run, 200)).modelCalls, 0);
    await api(page.context(), token, 'GET', `${run}/output`, 409);
  } finally {
    await page.context().close();
    await setRole(null);
  }
}

export async function exerciseConversationConsent({ admin, adminToken, projectApi, model, signInReader, nextStep }) {
  nextStep('publish the conversation example and check live consent permissions');
  const bundle = await api(admin, adminToken, 'GET', `${projectApi}/catalog/examples/order-agent-conversation`, 200);
  const publish = name => api(admin, adminToken, 'POST', `${projectApi}/workflows/publish`, 200, {
    ...bundle, workflow: { ...bundle.workflow, name }, provider: 'mock', modelVersionId: model.id,
  });
  const { deploymentId } = await publish(bundle.workflow.name);
  const alternate = await publish('order-agent-conversation-alternate');
  const { page, token, setRole } = await signInReader(`${projectApi}/deployments/${deploymentId}`);
  const context = page.context();
  const panel = page.getByRole('region', { name: 'Conversation consent', exact: true });
  const admission = page.getByRole('region', { name: 'Run admission', exact: true });
  const start = admission.getByRole('button', { name: 'Start run', exact: true });
  const open = panel.getByRole('button', { name: 'Open conversation', exact: true });
  const check = panel.getByRole('button', { name: 'Check conversation', exact: true });
  const idField = panel.getByLabel('Conversation ID', { exact: true });
  const conversations = `${projectApi}/conversations`;
  const runs = `${projectApi}/runs`;
  try {
    await heading(page, 'Published manifest');
    assert.equal(await panel.count(), 0);
    await api(context, token, 'GET', `${conversations}/${randomUUID()}`, 403);
    await setRole('operator');
    await page.getByRole('button', { name: 'Refresh workspace' }).click();
    await panel.getByRole('button', { name: 'Generate conversation ID' }).click();
    await page.waitForFunction(() => /^[0-9a-f-]{36}$/.test(
      document.querySelector('[aria-label="Conversation consent"] input')?.value ?? ''),
    );
    const id = await idField.inputValue();
    assert.match(id, /^[0-9a-f-]{36}$/);
    const conversation = `${conversations}/${id}`;
    const request = { deploymentId, conversationId: id, budgetUsd: 0.05, input: { orderId: 'ORD-1001' } };
    assert.equal(await open.isEnabled(), false);
    assert.equal(await start.isEnabled(), false);
    await api(context, token, 'POST', conversations, 422, { deploymentId, conversationId: id, consentAttested: false });
    await api(context, token, 'GET', conversation, 404);
    await assertAdmissionDenied(context, token, runs, { deploymentId, budgetUsd: request.budgetUsd, input: request.input });
    await panel.getByRole('checkbox', { name: /^I attest/ }).check();
    await open.click();
    await panel.getByText('Consent active', { exact: true }).waitFor();

    nextStep('check deployment binding and expired consent in run admission');
    await openDeployment(page, alternate.deploymentId);
    await idField.fill(id);
    await check.click();
    await panel.getByText('Different deployment', { exact: true }).waitFor();
    assert.equal(await start.isEnabled(), false);
    assert.equal(await panel.getByRole('button', { name: 'Revoke consent', exact: true }).count(), 0);
    await assertAdmissionDenied(context, token, runs, { ...request, deploymentId: alternate.deploymentId });
    await openDeployment(page, deploymentId);
    const conversationUrl = new URL(conversation, page.url()).href;
    // The worker suite expires the actual fixture row. This projection exercises the browser state alone.
    await page.route(conversationUrl, async route => {
      const response = await route.fetch();
      await route.fulfill({ response, json: { ...await response.json(), expiresAt: '2000-01-01T00:00:00Z' } });
    });
    await idField.fill(id);
    await check.click();
    await panel.getByText('Consent expired', { exact: true }).waitFor();
    assert.equal(await start.isEnabled(), false);
    await page.unroute(conversationUrl);
    await check.click();
    await panel.getByText('Consent active', { exact: true }).waitFor();

    nextStep('retry the same admission with the selected conversation and load accepted output');
    await admission.getByLabel(/^orderId/).fill(request.input.orderId);
    const attempts = [];
    let status;
    const runsUrl = new URL(runs, page.url()).href;
    await page.route(runsUrl, async route => {
      if (route.request().method() !== 'POST') return route.continue();
      attempts.push(route.request().postDataJSON());
      if (attempts.length === 2) status = (await route.fetch()).status();
      await route.abort();
    });
    await start.click();
    await page.getByRole('button', { name: 'Check run status', exact: true }).click();
    await page.getByRole('button', { name: 'Retry same admission', exact: true }).click();
    await page.getByRole('button', { name: 'Check run status', exact: true }).click();
    await heading(page, 'Run details');
    await page.unroute(runsUrl);
    assert.equal(status, 202);
    assert.equal(attempts.length, 2);
    assert.deepEqual(attempts[0], { ...request, runId: attempts[0].runId });
    assert.deepEqual(attempts[1], attempts[0]);
    const acceptedPath = `${runs}/${attempts[0].runId}`;
    assert.equal(await page.getByTestId('accepted-output').count(), 0);
    await page.getByRole('button', { name: 'Load accepted output', exact: true }).click({ timeout: 80_000 });
    const output = page.getByTestId('accepted-output');
    await output.waitFor();
    assert.equal(JSON.parse(await output.textContent()).citation, 'refund-policy@1');
    const acceptedConsent = await api(context, token, 'GET', conversation, 200);
    assert.equal(acceptedConsent.revision, 1);

    nextStep('keep consent revision and accepted output after a rejected turn');
    await openDeployment(page, deploymentId);
    await idField.fill(id);
    await check.click();
    await panel.getByText('Consent active', { exact: true }).waitFor();
    await admission.getByLabel(/^orderId/).fill('test@example.com');
    await start.click();
    await heading(page, 'Run details');
    await page.locator('wa-run-status-badge').getByText('Failed', { exact: true }).waitFor({ timeout: 80_000 });
    const rejectedPath = `${runs}/${new URL(page.url()).pathname.split('/').at(-1)}`;
    const rejected = await api(context, token, 'GET', rejectedPath, 200);
    assert.equal(rejected.modelCalls, 0);
    assert.equal(await page.getByRole('button', { name: 'Load accepted output', exact: true }).count(), 0);
    await api(context, token, 'GET', `${rejectedPath}/output`, 409);
    assert.deepEqual(await api(context, token, 'GET', conversation, 200), acceptedConsent);

    nextStep('revoke consent and remove its controls when operate access is withdrawn');
    await openDeployment(page, deploymentId);
    await idField.fill(id);
    await check.click();
    await panel.getByRole('button', { name: 'Revoke consent', exact: true }).click();
    await panel.getByRole('button', { name: 'Confirm consent revoke', exact: true }).click();
    await panel.getByText('Consent revoked', { exact: true }).waitFor();
    assert.equal(await start.isEnabled(), false);
    await assertAdmissionDenied(context, token, runs, request);
    const retainedOutput = await api(context, token, 'GET', `${acceptedPath}/output`, 200);
    assert.equal(retainedOutput.citation, 'refund-policy@1');
    await setRole('reader');
    await page.getByRole('button', { name: 'Refresh workspace' }).click();
    await panel.waitFor({ state: 'hidden' });
    await admission.waitFor({ state: 'hidden' });
    await api(context, token, 'GET', conversation, 403);
    await api(context, token, 'GET', `${acceptedPath}/output`, 403);
  } finally {
    await context.close();
    await setRole(null);
  }
}

async function assertAdmissionDenied(context, token, path, request) {
  const runId = randomUUID();
  await api(context, token, 'POST', path, 403, { ...request, runId });
  await api(context, token, 'GET', `${path}/${runId}`, 404);
}

async function openDeployment(page, deploymentId) {
  const section = page.getByRole('navigation', { name: 'Console navigation' }).getByRole('link', { name: 'Deployments', exact: true });
  if (!await section.isVisible()) await page.getByRole('button', { name: 'Toggle navigation' }).click();
  await section.click();
  await page.getByRole('region', { name: 'Deployment list' }).getByRole('link', { name: new RegExp(deploymentId) }).click();
  await heading(page, 'Published manifest');
}
