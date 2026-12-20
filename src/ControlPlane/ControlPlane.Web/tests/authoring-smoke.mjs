import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { readFile } from 'node:fs/promises';

export async function exerciseAuthoring({ browser, base, admin, adminToken, orgApi, projectApi, fixture, api, heading, signIn, failures, nextStep }) {
  nextStep('prepare mock entitlement and an editor account');
  let model = (await api(admin, adminToken, 'GET', '/v1/platform/model-versions?limit=100', 200)).find(row =>
    row.enabled && row.model.provider === 'mock' && row.price.inputUsdPerToken === 0.000002 &&
    row.price.outputUsdPerToken === 0.000004 && row.price.cachedInputUsdPerToken === 0);
  if (!model) {
    model = await api(admin, adminToken, 'POST', '/v1/platform/model-versions', 200, {
      provider: 'mock', inputUsdPerToken: 0.000002, outputUsdPerToken: 0.000004, cachedInputUsdPerToken: 0,
    });
  }
  for (const scope of [orgApi, projectApi]) {
    const path = `${scope}/model-entitlements`;
    const entitlement = (await api(admin, adminToken, 'GET', `${path}?limit=100`, 200)).find(item => item.id === model.id);
    if (!entitlement?.enabled) await api(admin, adminToken, 'PUT', `${path}/${model.id}`, 204, {
      enabled: true, expectedRevision: entitlement?.revision ?? 0,
    });
  }
  const username = `console-author-${fixture}`;
  const password = `${randomUUID()}-Author1!`;
  const user = await api(admin, adminToken, 'POST', '/v1/identity/users', 200, { username, password });
  const setRole = role => api(admin, adminToken, 'PUT', `${projectApi}/members`, 204, { subject: user.subject, role });
  await setRole('editor');

  const context = await browser.newContext({ baseURL: base.origin, viewport: { width: 1440, height: 960 } });
  const page = await context.newPage();
  page.on('pageerror', () => failures.push('Unhandled authoring browser error'));
  page.on('console', message => {
    if (/content security policy/i.test(message.text())) failures.push('Content Security Policy violation in authoring');
  });
  const projectUrl = `/console${projectApi.slice('/v1'.length)}`;
  try {
    nextStep('editor deep link, YAML import and example loading');
    const token = await signIn(page, `${projectUrl}/workflows/new`, username, password);
    await heading(page, 'New workflow');
    await page.getByText('Import YAML', { exact: true }).click();
    const yaml = await readFile(new URL('../../../../definitions/workflows/refund-dynamic-v2.yaml', import.meta.url), 'utf8');
    const agent = await readFile(new URL('../../../../definitions/agents/refund-reviewer.yaml', import.meta.url), 'utf8');
    await page.getByLabel('Workflow YAML', { exact: true }).fill(yaml);
    await page.getByRole('button', { name: 'Add agent YAML' }).click();
    await page.getByLabel('Agent YAML 1', { exact: true }).fill(agent);
    await page.getByRole('button', { name: 'Import definition' }).click();
    await page.getByRole('button', { name: 'Save and pin orders.refund-reviewer' }).waitFor();
    const imported = JSON.parse(await page.getByLabel('Workflow JSON').inputValue());
    assert.equal(imported.name, 'refund-dynamic');
    assert.equal(imported.version, 2);

    nextStep('save the example agents with exact pins');
    await page.getByLabel('Catalog example').selectOption('order-agent-collaboration');
    await page.getByRole('button', { name: 'Load example' }).click();
    await page.getByRole('button', { name: 'Save and pin orders.grounded-reviewer' }).click();
    await page.getByRole('button', { name: 'Save and pin orders.grounded-verifier' }).click();
    await page.getByRole('region', { name: 'Imported agents' }).waitFor({ state: 'hidden' });
    nextStep('select the model and save the workflow draft');
    await page.getByRole('combobox', { name: /^Provider/ }).selectOption('mock');
    await page.getByLabel('Model version ID').fill(model.id);
    await page.getByRole('button', { name: 'Save draft', exact: true }).click();
    await heading(page, 'order-agent-collaboration');
    await page.getByRole('region', { name: 'Workflow topology' }).getByText('verify', { exact: true }).first().waitFor();
    const draftId = new URL(page.url()).pathname.split('/').at(-1);
    const original = await api(context, token, 'GET', `${projectApi}/drafts/${draftId}`, 200);
    assert.equal(original.draft.revision, 1);
    assert.equal(original.definition.agents.length, 0);
    assert.equal(original.definition.agentDrafts.length, 2);
    assert.equal(original.definition.modelVersionId, model.id);
    for (const pin of original.definition.agentDrafts) {
      const saved = await api(context, token, 'GET', `${projectApi}/drafts/${pin.id}`, 200);
      assert.equal(saved.draft.kind, 'agent');
      assert.equal(saved.draft.revision, pin.revision);
    }
    assert.equal(await page.getByRole('button', { name: /^Publish revision/ }).count(), 0);
    await api(context, token, 'POST', `${projectApi}/drafts/${draftId}/publish`, 403, { expectedRevision: 1 });

    nextStep('preserve local edits on a 409 and validate the recovered revision');
    const local = { ...original.definition.workflow, maxCostUsd: 0.75 };
    await page.getByLabel('Workflow JSON').fill(JSON.stringify(local, null, 2));
    await api(admin, adminToken, 'PUT', `${projectApi}/drafts/workflows`, 200, {
      id: draftId, expectedRevision: 1, definition: { ...original.definition, workflow: { ...original.definition.workflow, maxCostUsd: 0.9 } },
    });
    await page.getByRole('button', { name: 'Save draft', exact: true }).click();
    await heading(page, 'Review the server revision');
    assert.equal(JSON.parse(await page.getByLabel('Workflow JSON').inputValue()).maxCostUsd, 0.75);
    const unchanged = await api(context, token, 'GET', `${projectApi}/drafts/${draftId}`, 200);
    assert.equal(unchanged.draft.revision, 2);
    assert.equal(unchanged.definition.workflow.maxCostUsd, 0.9);
    await page.getByRole('button', { name: 'Compare saved revision' }).click();
    await page.getByText('Server revision 2', { exact: true }).waitFor();
    await page.getByRole('button', { name: 'Keep my edits' }).click();
    await page.getByRole('button', { name: 'Save draft', exact: true }).click();
    await page.getByRole('button', { name: 'Validate revision 3' }).click();
    await heading(page, 'Validation passed');

    nextStep('publish the exact saved revision with an independent publisher grant');
    await setRole('publisher');
    await page.getByRole('button', { name: 'Refresh workspace' }).click();
    await page.getByRole('button', { name: 'Publish revision 3', exact: true }).click();
    assert.equal(await page.getByRole('button', { name: 'Save draft', exact: true }).count(), 0);
    await api(context, token, 'POST', `${projectApi}/drafts/${draftId}/validate`, 403, { expectedRevision: 3 });
    await page.getByRole('button', { name: 'Confirm publication' }).click();
    await page.getByText('Published revision 3.', { exact: true }).waitFor();
    const published = await api(context, token, 'GET', `${projectApi}/drafts/${draftId}`, 200);
    assert.equal(published.draft.publishedRevision, 3);
    const deploymentId = published.draft.publishedDeployment;
    const repeated = await api(context, token, 'POST', `${projectApi}/drafts/${draftId}/publish`, 200, { expectedRevision: 3 });
    assert.equal(repeated.deploymentId, deploymentId);
    await page.getByRole('link', { name: 'Deployment', exact: true }).click();
    await heading(page, 'Published manifest');
    assert.equal(await page.getByRole('button', { name: 'Start run' }).count(), 0);

    nextStep('operator admission retries reuse the same payload and recover the committed run');
    await setRole('operator');
    await page.getByRole('button', { name: 'Refresh workspace' }).click();
    await page.getByLabel(/^orderId/).fill('ORD-1001');
    const attempts = [];
    const admission = `${base.origin}${projectApi}/runs`;
    let committedStatus;
    await page.route(admission, async route => {
      if (route.request().method() !== 'POST') return route.continue();
      attempts.push(route.request().postDataJSON());
      if (attempts.length === 2) committedStatus = (await route.fetch()).status();
      await route.abort();
    });
    await page.getByRole('button', { name: 'Start run' }).click();
    await page.getByRole('button', { name: 'Check run status' }).click();
    await page.getByRole('button', { name: 'Retry same admission' }).click();
    await page.getByRole('button', { name: 'Check run status' }).click();
    await heading(page, 'Run details');
    await page.unroute(admission);
    assert.equal(committedStatus, 202);
    assert.equal(attempts.length, 2);
    assert.deepEqual(attempts[0], attempts[1]);
    assert.equal(attempts[0].deploymentId, deploymentId);
    const runId = attempts[0].runId;
    assert.equal(new URL(page.url()).pathname, `${projectUrl}/runs/${runId}`);

    nextStep('observe durable receipts, accepted output and the priced ledger');
    const loadOutput = page.getByRole('button', { name: 'Load accepted output' });
    await loadOutput.waitFor({ timeout: 130_000 });
    await loadOutput.click();
    const output = page.getByTestId('accepted-output');
    await output.waitFor();
    assert.ok(JSON.parse(await output.textContent()).decision);
    await page.getByRole('region', { name: 'Step receipts table' }).getByText('review', { exact: true }).waitFor();
    await page.getByRole('region', { name: 'Step receipts table' }).getByText('verify', { exact: true }).waitFor();
    await page.getByRole('region', { name: 'Usage ledger table' }).getByText(model.model.priceVersionId, { exact: true }).first().waitFor();
    const run = await api(context, token, 'GET', `${projectApi}/runs/${runId}`, 200);
    assert.equal(run.status, 'completed');
    assert.equal(run.modelCalls, 3);
    assert.equal(run.reserved, 0);
    assert.ok(Math.abs(run.spent - 0.001104) < 1e-9);
    await api(admin, adminToken, 'POST', `${projectApi}/runs`, 202, attempts[0]);
    const replay = await api(context, token, 'GET', `${projectApi}/runs/${runId}`, 200);
    assert.equal(replay.modelCalls, run.modelCalls);
    assert.equal(replay.spent, run.spent);
    const rows = await api(context, token, 'GET', `${projectApi}/runs?limit=50`, 200);
    assert.equal(rows.filter(row => row.deploymentId === deploymentId).length, 1);

    nextStep('reader can inspect receipts with output access revoked');
    await setRole('reader');
    await page.getByRole('button', { name: 'Refresh workspace' }).click();
    await output.waitFor({ state: 'hidden' });
    assert.equal(await page.getByRole('button', { name: 'Load accepted output' }).count(), 0);
    await api(context, token, 'GET', `${projectApi}/runs/${runId}/output`, 403);
    await page.getByRole('region', { name: 'Step receipts table' }).waitFor();
  } finally {
    await context.close();
  }
}
