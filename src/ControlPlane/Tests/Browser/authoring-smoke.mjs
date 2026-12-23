import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import { isDeepStrictEqual } from 'node:util';
import { api, heading } from './console-smoke-client.mjs';

export async function exerciseAuthoring({ browser, base, admin, adminToken, projectApi, otherProjectApi, model, fixture, signIn, failures, nextStep, localAuthor }) {
  nextStep('prepare an editor account in the project with the new model grant');
  const username = `console-author-${fixture}`;
  const password = `${randomUUID()}-Author1!`;
  const user = localAuthor ? { subject: localAuthor } :
    await api(admin, adminToken, 'POST', '/v1/identity/users', 200, { username, password });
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
    assert.equal(imported.version, 7);

    nextStep('save the example agents with exact pins');
    await page.getByLabel('Catalog example').selectOption('order-agent-collaboration');
    await page.getByRole('button', { name: 'Load example' }).click();
    await page.getByRole('button', { name: 'Save and pin orders.grounded-reviewer' }).click();
    await page.getByRole('button', { name: 'Save and pin orders.grounded-verifier' }).click();
    await page.getByRole('region', { name: 'Imported agents' }).waitFor({ state: 'hidden' });
    nextStep('select an exact agent revision beyond the first picker page');
    const agentDrafts = `${projectApi}/drafts`;
    const reviewer = (await api(context, token, 'GET', `${agentDrafts}?kind=agent`, 200))
      .find(row => row.name === 'orders.grounded-reviewer');
    const reviewerDefinition = (await api(context, token, 'GET', `${agentDrafts}/${reviewer.id}`, 200)).definition;
    for (let i = 0; i < 12; i++) {
      await api(context, token, 'PUT', `${agentDrafts}/agents`, 201, {
        id: randomUUID(), expectedRevision: 0, definition: { ...reviewerDefinition, name: `orders.picker-agent-${i}` },
      });
    }
    await page.getByRole('listitem').filter({ has: page.getByRole('link', { name: reviewer.id }) })
      .getByRole('button', { name: 'Remove pin' }).click();
    await page.getByRole('button', { name: 'Browse agent drafts' }).click();
    const agentPicker = page.getByRole('region', { name: 'Agent draft picker' });
    const reviewerChoice = agentPicker.getByRole('button', { name: `Pin ${reviewer.name} ${reviewer.id}` });
    const nextAgents = agentPicker.getByRole('button', { name: 'Next page' });
    await nextAgents.waitFor();
    assert.equal(await reviewerChoice.count(), 0);
    await nextAgents.click();
    await reviewerChoice.click();

    nextStep('select the model and save the workflow draft');
    await page.getByRole('combobox', { name: /^Provider/ }).selectOption('mock');
    await page.getByRole('button', { name: 'Browse model versions' }).click();
    await page.getByRole('region', { name: 'Model version picker' })
      .getByRole('button', { name: `Pin ${model.model.model} ${model.id}` }).click();
    // Draft storage retains the full decimal, including values the compiler rejects.
    const preciseCost = '0.9999999999999999999999999999';
    await setField(page, 'Maximum cost (USD)', preciseCost);
    const loadedWorkflow = JSON.parse(await page.getByLabel('Workflow JSON').inputValue());
    await page.getByRole('combobox', { name: 'Workflow node', exact: true }).selectOption('0');
    await setField(page, 'Timeout (seconds)', '39');
    const expectedWorkflow = structuredClone(loadedWorkflow);
    expectedWorkflow.nodes[0].timeoutSeconds = 39;
    await page.getByRole('button', { name: 'Save draft', exact: true }).click();
    await heading(page, 'order-agent-collaboration');
    await page.getByRole('region', { name: 'Workflow topology' }).getByText('verify', { exact: true }).first().waitFor();
    const draftId = new URL(page.url()).pathname.split('/').at(-1);
    const original = await api(context, token, 'GET', `${projectApi}/drafts/${draftId}`, 200);
    assert.equal(original.draft.revision, 1);
    assert.equal(original.definition.agents.length, 0);
    assert.equal(original.definition.agentDrafts.length, 2);
    assert.equal(original.definition.modelVersionId, model.id);
    assert.deepEqual(original.definition.workflow, expectedWorkflow);
    const wireDraft = await context.request.get(`${agentDrafts}/${draftId}`, { headers: { Authorization: token } });
    assert.ok((await wireDraft.text()).includes(preciseCost), 'Typed node edits preserve the authored decimal token');
    assert.deepEqual(original.definition.agentDrafts.find(pin => pin.id === reviewer.id),
      { id: reviewer.id, revision: reviewer.revision });
    const pinnedAgents = new Map();
    for (const pin of original.definition.agentDrafts) {
      const saved = await api(context, token, 'GET', `${projectApi}/drafts/${pin.id}`, 200);
      assert.equal(saved.draft.kind, 'agent');
      assert.equal(saved.draft.revision, pin.revision);
      pinnedAgents.set(saved.draft.name, saved.definition);
    }
    assert.equal(await page.getByRole('button', { name: /^Publish revision/ }).count(), 0);
    await api(context, token, 'POST', `${projectApi}/drafts/${draftId}/publish`, 403, { expectedRevision: 1 });
    nextStep('let the server compiler reject the saved high-precision budget');
    const rejection = page.waitForResponse(response =>
      new URL(response.url()).pathname === `${agentDrafts}/${draftId}/validate` && response.request().method() === 'POST');
    await page.getByRole('button', { name: 'Validate revision 1' }).click();
    assert.equal((await rejection).status(), 422);
    await page.getByRole('alert').waitFor();

    nextStep('load the saved workflow revision in a second tab');
    await setField(page, 'Maximum cost (USD)', '0.75');
    const peerContext = await browser.newContext({ baseURL: base.origin });
    try {
      const peer = await peerContext.newPage();
      await signIn(peer, `${projectUrl}/workflows/${draftId}`, username, password);
      await heading(peer, 'order-agent-collaboration');
      nextStep('save the typed edit in the second tab');
      await setField(peer, 'Maximum cost (USD)', '0.9');
      await peer.getByRole('button', { name: 'Save draft', exact: true }).click();
      await peer.getByText('Saved revision 2.', { exact: true }).waitFor();
    } finally {
      await peerContext.close();
    }
    nextStep('reject a stale save and preserve the first tab working copy');
    const staleSave = page.waitForResponse(response => new URL(response.url()).pathname === `${agentDrafts}/workflows` &&
      response.request().method() === 'PUT');
    await page.getByRole('button', { name: 'Save draft', exact: true }).click();
    assert.equal((await staleSave).status(), 409);
    await heading(page, 'Review the server revision');
    assert.equal(JSON.parse(await page.getByLabel('Workflow JSON').inputValue()).maxCostUsd, 0.75);
    const unchanged = await api(context, token, 'GET', `${projectApi}/drafts/${draftId}`, 200);
    assert.equal(unchanged.draft.revision, 2);
    assert.equal(unchanged.definition.workflow.maxCostUsd, 0.9);
    assert.deepEqual(unchanged.definition.agentDrafts, original.definition.agentDrafts);
    assert.equal(unchanged.definition.modelVersionId, model.id);
    await page.getByRole('button', { name: 'Compare saved revision' }).click();
    await page.getByText('Server revision 2', { exact: true }).waitFor();
    await page.getByRole('button', { name: 'Keep my edits' }).click();
    await page.getByRole('button', { name: 'Save draft', exact: true }).click();
    await page.getByRole('button', { name: 'Validate revision 3' }).click();
    await heading(page, 'Validation passed');
    const recovered = await api(context, token, 'GET', `${projectApi}/drafts/${draftId}`, 200);
    assert.equal(recovered.draft.revision, 3);
    assert.equal(recovered.definition.workflow.maxCostUsd, 0.75);
    assert.deepEqual(recovered.definition.workflow.nodes, expectedWorkflow.nodes);
    assert.deepEqual(recovered.definition.agentDrafts, original.definition.agentDrafts);
    assert.equal(recovered.definition.modelVersionId, model.id);

    nextStep('inspect an archived draft without edit or pin actions');
    const archiveId = randomUUID();
    await api(context, token, 'PUT', `${agentDrafts}/agents`, 201, {
      id: archiveId, expectedRevision: 0, definition: { ...reviewerDefinition, name: 'orders.archived-picker-agent' },
    });
    await api(context, token, 'DELETE', `${agentDrafts}/${archiveId}?expectedRevision=1`, 204);
    const archiveContext = await browser.newContext({ baseURL: base.origin });
    try {
      const archived = await archiveContext.newPage();
      const archiveToken = await signIn(archived, `${projectUrl}/agents/${archiveId}`, username, password);
      await heading(archived, 'orders.archived-picker-agent');
      await archived.getByText(/Draft revision .*Archived/).waitFor();
      assert.equal(await archived.getByLabel('Definition version', { exact: true }).isEditable(), false);
      assert.equal(await archived.getByLabel('Agent JSON').isEditable(), false);
      assert.equal(await archived.getByRole('button', { name: 'Save draft', exact: true }).count(), 0);
      const active = await api(archiveContext, archiveToken, 'GET', `${agentDrafts}?kind=agent&limit=100`, 200);
      assert.ok(active.every(row => row.id !== archiveId));
    } finally {
      await archiveContext.close();
    }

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
    const { manifest } = await api(context, token, 'GET', `${projectApi}/deployments/${deploymentId}`, 200);
    assert.equal(manifest.Plan.MaxCostUsd, recovered.definition.workflow.maxCostUsd);
    assert.equal(manifest.ModelVersionId, model.id);
    assert.equal(manifest.PriceVersionId, model.model.priceVersionId);
    const pins = page.getByRole('region', { name: 'Deployment pins' });
    await pins.getByText(model.id, { exact: true }).first().waitFor();
    await pins.getByText(model.model.priceVersionId, { exact: true }).first().waitFor();
    for (const [nodeId, agentName] of [['review', 'orders.grounded-reviewer'], ['verify', 'orders.grounded-verifier']]) {
      const node = manifest.Plan.Nodes.find(item => item.Id === nodeId);
      const version = await api(context, token, 'GET', `${projectApi}/catalog/versions/${node.CapabilityVersionId}`, 200);
      const draft = pinnedAgents.get(agentName);
      assert.equal(version.digest, node.CapabilityDigest);
      assert.equal(version.definition.Name, agentName);
      assert.equal(version.definition.Version, draft.version);
      assert.ok(version.definition.Instruction === draft.instruction, 'Published instruction differs from the pinned agent draft');
    }
    nextStep('browse and compare immutable canonical definitions from the deployment');
    const workflowVersionId = manifest.Plan.WorkflowVersionId;
    const capabilityId = manifest.Plan.Nodes.find(node => node.Id === 'review').CapabilityVersionId;
    const workflowVersion = await api(context, token, 'GET', `${projectApi}/catalog/versions/${workflowVersionId}`, 200);
    const capability = await api(context, token, 'GET', `${projectApi}/catalog/versions/${capabilityId}`, 200);
    if (otherProjectApi) {
      await api(admin, adminToken, 'GET', `${otherProjectApi}/catalog/versions/${workflowVersionId}`, 404);
    }
    const versionContext = await browser.newContext({ baseURL: base.origin });
    try {
      const direct = await versionContext.newPage();
      await signIn(direct, `${projectUrl}/catalog/versions/${capabilityId}`, username, password);
      await heading(direct, 'Published version');
      await direct.getByRole('region', { name: 'Canonical definition', exact: true })
        .getByText(capability.digest, { exact: true }).waitFor();
    } finally {
      await versionContext.close();
    }
    await pins.getByRole('link', { name: workflowVersionId, exact: true }).click();
    await heading(page, 'Published version');
    const canonical = page.getByRole('region', { name: 'Canonical definition', exact: true });
    await canonical.getByText(workflowVersion.digest, { exact: true }).waitFor();
    assert.ok(isDeepStrictEqual(JSON.parse(await canonical.locator('pre').textContent()), workflowVersion.definition),
      'Canonical workflow displayed by the Console matches the version API');
    const comparator = page.getByLabel('Compare with version ID');
    await comparator.fill(workflowVersionId);
    await page.getByRole('button', { name: 'Compare', exact: true }).click();
    await page.getByText('Digests match.', { exact: true }).waitFor();
    await comparator.fill(capabilityId);
    await page.getByRole('button', { name: 'Compare', exact: true }).click();
    await page.getByText('Digests differ.', { exact: true }).waitFor();
    const comparison = page.getByRole('region', { name: 'Comparison definition', exact: true });
    await comparison.getByText(capability.digest, { exact: true }).waitFor();
    assert.ok(isDeepStrictEqual(JSON.parse(await comparison.locator('pre').textContent()), capability.definition),
      'Canonical capability displayed by the Console matches the version API');
    await comparator.fill(randomUUID());
    await page.getByRole('button', { name: 'Compare', exact: true }).click();
    await heading(page, 'Workspace or resource unavailable');
    assert.equal(await comparison.count(), 0);
    await page.getByRole('button', { name: 'Clear comparison' }).click();
    await page.getByRole('link', { name: 'Published versions', exact: true }).click();
    await heading(page, 'Published versions');
    const workflowFilter = page.waitForResponse(response => {
      const url = new URL(response.url());
      return url.pathname === `${projectApi}/catalog/versions` && url.searchParams.get('kind') === 'workflow' && response.ok();
    });
    await page.getByLabel('Version kind').selectOption('workflow');
    await workflowFilter;
    const versionList = page.getByRole('region', { name: 'Published version list' });
    await versionList.getByRole('link', { name: new RegExp(workflowVersionId) }).waitFor();
    await versionList.getByRole('link', { name: new RegExp(capabilityId) }).waitFor({ state: 'hidden' });
    await page.getByRole('link', { name: 'Catalog', exact: true }).click();
    await heading(page, 'Catalog');
    const registeredWorkflows = await api(context, token, 'GET', `${projectApi}/catalog/workflows`, 200);
    const registeredCapabilities = await api(context, token, 'GET', `${projectApi}/catalog/capabilities`, 200);
    assert.ok(registeredWorkflows.length && registeredCapabilities.length);
    await page.getByRole('region', { name: 'Registered workflows', exact: true })
      .getByText(`${registeredWorkflows[0].name}@${registeredWorkflows[0].version}`, { exact: true }).waitFor();
    await page.getByRole('region', { name: 'Registered capabilities', exact: true })
      .getByText(`${registeredCapabilities[0].reference} · ${registeredCapabilities[0].kind}`, { exact: true }).waitFor();
    await page.getByRole('link', { name: 'Deployments', exact: true }).click();
    await page.getByRole('link', { name: new RegExp(deploymentId) }).click();
    await heading(page, 'Published manifest');
    assert.equal(await page.getByRole('button', { name: 'Start run' }).count(), 0);
    await api(context, token, 'POST', `${projectApi}/runs`, 403, {
      runId: randomUUID(), deploymentId, budgetUsd: 0.05, input: { orderId: 'ORD-1001' },
    });

    nextStep('operator admission retries reuse the same payload and recover the committed run');
    await setRole('operator');
    await page.getByRole('button', { name: 'Refresh workspace' }).click();
    await api(context, token, 'POST', `${projectApi}/drafts/${draftId}/publish`, 403, { expectedRevision: 3 });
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
    const runPath = `${projectApi}/runs/${runId}`;
    const ledgerPath = `${projectApi}/finops/runs/${runId}/ledger`;

    if (localAuthor) {
      await page.locator('wa-run-status-badge').getByText('Accepted', { exact: true }).waitFor();
      const run = await api(context, token, 'GET', runPath, 200);
      assert.equal(run.status, 'accepted');
      assert.equal(run.modelCalls, 0);
      assert.deepEqual(await api(context, token, 'GET', ledgerPath, 200), []);
      assert.equal(await page.getByRole('button', { name: 'Load accepted output' }).count(), 0);
      await assertSingleRun();
      return attempts[0];
    }

    nextStep('observe durable receipts, accepted output and the priced ledger');
    const loadOutput = page.getByRole('button', { name: 'Load accepted output' });
    await loadOutput.waitFor({ timeout: 130_000 });
    await loadOutput.click();
    const output = page.getByTestId('accepted-output');
    await output.waitFor();
    const accepted = await api(context, token, 'GET', `${runPath}/output`, 200);
    assert.equal(accepted.decision, 'review');
    assert.equal(accepted.citation, 'refund-policy@1');
    const displayed = JSON.parse(await output.textContent());
    assert.ok(JSON.stringify(displayed) === JSON.stringify(accepted), 'The displayed output differs from the accepted artifact');
    const stepTimeline = page.getByRole('region', { name: 'Step receipts', exact: true });
    const steps = await api(context, token, 'GET', `${runPath}/steps`, 200);
    for (const nodeId of ['review', 'verify']) {
      const row = stepTimeline.getByRole('listitem').filter({ has: page.getByText(nodeId, { exact: true }) });
      await row.getByText('Completed', { exact: true }).waitFor();
      const [receipt] = steps.filter(step => step.nodeId === nodeId && step.state === 'completed');
      assert.equal(receipt?.capabilityVersionId, manifest.Plan.Nodes.find(node => node.Id === nodeId).CapabilityVersionId);
      await row.locator('summary').press('Enter');
      await row.getByText(receipt.invocationId, { exact: true }).waitFor();
    }
    const toolRow = page.getByRole('region', { name: 'Tool receipts table' })
      .getByRole('row').filter({ hasText: 'orders.http-lookup.v1' });
    await toolRow.getByRole('cell', { name: 'confirmed', exact: true }).waitFor();
    await page.getByRole('region', { name: 'Usage ledger table' }).getByText(model.model.priceVersionId, { exact: true }).first().waitFor();
    await page.getByRole('region', { name: 'Usage ledger table' }).getByRole('cell', { name: '0.000368 USD', exact: true }).first().waitFor();
    const run = await api(context, token, 'GET', runPath, 200);
    assert.equal(run.status, 'completed');
    assert.equal(run.modelCalls, 3);
    assert.equal(run.reserved, 0);
    assert.ok(Math.abs(run.spent - 0.001104) < 1e-9);
    const tools = await api(context, token, 'GET', `${runPath}/tools`, 200);
    assert.equal(tools.length, 1);
    assert.equal(tools[0].nodeId, 'review');
    assert.equal(tools[0].handler, 'orders.http-lookup.v1');
    assert.equal(tools[0].state, 'confirmed');
    const ledger = await api(context, token, 'GET', ledgerPath, 200);
    assert.equal(new Set(ledger.map(entry => entry.callId)).size, run.modelCalls);
    assert.ok(ledger.every(entry => entry.priceVersion === manifest.PriceVersionId));
    assert.ok(Math.abs(ledger.reduce((sum, entry) => sum + entry.reservedDelta, 0) - run.reserved) < 1e-9);
    assert.ok(Math.abs(ledger.reduce((sum, entry) => sum + entry.spentDelta, 0) - run.spent) < 1e-9);
    await api(context, token, 'POST', `${projectApi}/runs`, 202, attempts[0]);
    const replay = await api(context, token, 'GET', runPath, 200);
    assert.equal(replay.modelCalls, run.modelCalls);
    assert.equal(replay.spent, run.spent);
    assert.deepEqual(await api(context, token, 'GET', ledgerPath, 200), ledger);
    assert.deepEqual(await api(context, token, 'GET', `${runPath}/steps`, 200), steps);
    assert.deepEqual(await api(context, token, 'GET', `${runPath}/tools`, 200), tools);
    await assertSingleRun();

    nextStep('reader can inspect receipts with output access revoked');
    await setRole('reader');
    await page.getByRole('button', { name: 'Refresh workspace' }).click();
    await output.waitFor({ state: 'hidden' });
    assert.equal(await page.getByRole('button', { name: 'Load accepted output' }).count(), 0);
    await api(context, token, 'GET', `${runPath}/output`, 403);
    await page.getByRole('region', { name: 'Step receipts', exact: true }).waitFor();
    async function assertSingleRun() {
      const rows = await api(context, token, 'GET', `${projectApi}/runs?limit=50`, 200);
      assert.deepEqual(rows.filter(row => row.deploymentId === deploymentId).map(row => row.runId), [runId]);
    }
    return attempts[0];
  } finally {
    await context.close();
  }
}

async function setField(page, name, value) {
  const field = page.getByLabel(name, { exact: true });
  await field.fill(value);
  await field.press('Tab');
}

export async function exerciseModelPickerPagination({ browser, base, admin, adminToken, projectApi, orgApi, signIn, watch, nextStep }) {
  nextStep('browse a later entitlement page and persist the exact per-agent model pin');
  const models = new Set();
  for (let i = 10; i < 23; i++) {
    const fixture = await api(admin, adminToken, 'POST', '/v1/platform/model-versions', 200, {
      provider: 'mock', inputUsdPerToken: 0.000002, outputUsdPerToken: 0.000004,
      cachedInputUsdPerToken: Number(`0.0000000000${i}`),
    });
    models.add(fixture.id);
    await api(admin, adminToken, 'PUT', `${orgApi}/model-entitlements/${fixture.id}`, 204, {
      expectedRevision: 0, enabled: true,
    });
  }
  const laterModels = await api(admin, adminToken, 'GET', `${projectApi}/model-entitlements?offset=12&limit=100`, 200);
  const target = laterModels.find(row => models.has(row.id));
  assert.ok(target);
  await api(admin, adminToken, 'PUT', `${projectApi}/model-entitlements/${target.id}`, 204, {
    expectedRevision: 0, enabled: true,
  });

  const active = await api(admin, adminToken, 'GET', `${projectApi}/drafts?kind=agent&limit=100`, 200);
  const fixtureAgent = active.find(row => row.name === 'orders.picker-agent-0');
  const agentPath = `${projectApi}/drafts/${fixtureAgent.id}`;
  const before = await api(admin, adminToken, 'GET', agentPath, 200);
  const context = await browser.newContext({ baseURL: base.origin, viewport: { width: 390, height: 844 } });
  try {
    const page = await context.newPage();
    watch(page);
    await signIn(page, `/console${projectApi.slice(3)}/agents/${fixtureAgent.id}`);
    await heading(page, fixtureAgent.name);
    await page.getByRole('button', { name: 'Browse model versions', exact: true }).click();
    const picker = page.getByRole('region', { name: 'Model version picker' });
    const exactChoice = picker.getByRole('button', { name: `Pin ${target.model.model} ${target.id}` });
    await picker.getByText('Page 1', { exact: true }).waitFor();
    assert.equal(await exactChoice.count(), 0);
    await picker.getByRole('button', { name: 'Next page' }).click();
    await picker.getByText(`Price ${target.model.priceVersionId}`, { exact: true }).waitFor();
    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
    await exactChoice.click();
    await picker.waitFor({ state: 'hidden' });
    assert.equal(JSON.parse(await page.getByLabel('Agent JSON').inputValue()).modelVersionId, target.id);
    assert.equal(await page.getByLabel('Agent model version ID', { exact: true }).inputValue(), target.id);
    await page.getByRole('button', { name: 'Save draft', exact: true }).click();
    await page.getByText('Saved revision 2.', { exact: true }).waitFor();
    const after = await api(admin, adminToken, 'GET', agentPath, 200);
    assert.equal(after.draft.revision, 2);
    assert.ok(isDeepStrictEqual(after.definition, { ...before.definition, modelVersionId: target.id }),
      'The saved agent preserves its DSL fields and exact model pin');
  } finally {
    await context.close();
  }
}
