import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { api, heading } from './console-smoke-client.mjs';

const gateId = 'review-gate';

export async function exerciseApprovals({ page, adminToken, projectApi, model, nextStep, signInReader }) {
  nextStep('publish the parallel approval example and verify reader permissions');
  const deploymentId = await publishApproval(page, adminToken, projectApi, model);
  const approved = await openRun(page, adminToken, projectApi, deploymentId);
  const approval = await signInReader(approved);
  try {
    const readerPage = approval.page;
    const row = approvalRow(readerPage);
    await row.getByText('pending', { exact: true }).waitFor();
    const timeline = readerPage.getByRole('region', { name: 'Step receipts', exact: true });
    const fork = timeline.getByRole('listitem').filter({ has: readerPage.getByText('fan-out', { exact: true }) });
    await fork.getByText('Parallel activation', { exact: true }).waitFor();
    await fork.getByText('Completed', { exact: true }).waitFor();
    assert.equal(await row.getByRole('button', { name: 'Approve' }).count(), 0);
    assert.equal(await row.getByRole('button', { name: 'Reject' }).count(), 0);
    await api(readerPage.context(), approval.token, 'POST', decisionPath(approved), 403,
      { commandId: randomUUID(), decision: 'approve' });

    await approval.setRole('operator');
    await readerPage.getByRole('button', { name: 'Refresh workspace' }).click();
    await readerPage.getByRole('button', { name: 'Approve', exact: true }).waitFor();
    await api(readerPage.context(), approval.token, 'POST', `${projectApi}/deployments/${deploymentId}/revoke`, 403);

    nextStep('recover an approval committed before the browser lost its response');
    const command = await loseDecisionResponse(readerPage, approved, 'Approve', true);
    const saved = await checkGate(readerPage, approval.token, approved, 'approve', command.commandId);
    assert.equal(saved.deadline, await row.locator('time').getAttribute('datetime'));
    assert.equal(await row.getByRole('button').count(), 0);
    await api(page.context(), adminToken, 'POST', decisionPath(approved), 204, command);
    await api(page.context(), adminToken, 'POST', decisionPath(approved), 409, { ...command, decision: 'reject' });
    await api(page.context(), adminToken, 'POST', decisionPath(approved), 409, { ...command, commandId: randomUUID() });
    await readerPage.getByRole('button', { name: 'Refresh run' }).click();
    assert.deepEqual(await checkGate(readerPage, approval.token, approved, 'approve', command.commandId), saved);
    await checkOutcome(page, adminToken, approved, 'approved');
  } finally {
    await approval.page.context().close();
    await approval.setRole(null);
  }

  nextStep('retry the same rejected-gate intent after a request lost before commit');
  const rejected = await openRun(page, adminToken, projectApi, deploymentId);
  const reject = await loseDecisionResponse(page, rejected, 'Reject', false);
  const retry = page.waitForResponse(response => new URL(response.url()).pathname === decisionPath(rejected) &&
    response.request().method() === 'POST');
  await approvalRow(page).getByRole('button', { name: 'Retry rejection', exact: true }).click();
  const reply = await retry;
  assert.equal(reply.status(), 204);
  assert.deepEqual(reply.request().postDataJSON(), reject);
  await checkGate(page, adminToken, rejected, 'reject', reject.commandId);
  await checkOutcome(page, adminToken, rejected, 'rejected');

  nextStep('wait for the parallel approval deadline and reject a late decision');
  const shortDeployment = await publishApproval(page, adminToken, projectApi, model, 12);
  const expired = await openRun(page, adminToken, projectApi, shortDeployment);
  await checkGate(page, adminToken, expired, 'timeout', null);
  assert.equal(await approvalRow(page).getByRole('button').count(), 0);
  await api(page.context(), adminToken, 'POST', decisionPath(expired), 409,
    { commandId: randomUUID(), decision: 'approve' });
  await checkOutcome(page, adminToken, expired, 'approval-timeout');
  return deploymentId;
}

export async function exerciseDeploymentRevocation({
  page, adminToken, projectApi, model, nextStep, deploymentId,
}) {
  const loseResponse = !!deploymentId;
  deploymentId ??= await publishApproval(page, adminToken, projectApi, model);
  const context = page.context();
  const path = `${projectApi}/deployments/${deploymentId}`;
  const before = await api(context, adminToken, 'GET', path, 200);
  await openExecution(page, 'Deployments', path);
  await heading(page, 'refund-parallel-approval');
  const topology = page.getByRole('region', { name: 'Workflow topology' });
  const stages = topology.getByRole('list', { name: 'Workflow dependency order' }).locator(':scope > li');
  await stages.first().getByText('Entrypoint', { exact: true }).waitFor();
  assert.deepEqual(await stages.nth(2).locator('strong').allTextContents(), ['advisor', 'reviewer']);
  await stages.nth(3).getByText('merge', { exact: true }).first().waitFor();
  await topology.getByText('Default', { exact: true }).waitFor();
  const panel = page.getByRole('region', { name: 'Deployment access' });
  const revoke = panel.getByRole('button', { name: 'Revoke deployment' });
  const confirm = panel.getByRole('button', { name: 'Confirm revoke' });

  nextStep('confirm and re-read live deployment access after revoke');
  await revoke.click();
  await panel.getByRole('button', { name: 'Keep enabled' }).click();
  await confirm.waitFor({ state: 'detached' });
  assert.deepEqual(await api(context, adminToken, 'GET', path, 200), before);

  const endpoint = new URL(`${path}/revoke`, page.url()).href;
  let committedStatus;
  if (loseResponse) {
    await page.route(endpoint, async route => {
      committedStatus = (await route.fetch({ maxRetries: 0 })).status();
      await route.abort('failed');
    }, { times: 1 });
  }
  await revoke.click();
  await confirm.click();
  await page.getByText('Revoked', { exact: true }).waitFor();
  if (loseResponse) assert.equal(committedStatus, 204);
  assert.equal(await page.getByRole('heading', { name: 'Run deployment' }).count(), 0);
  assert.equal(await revoke.count(), 0);
  const after = await api(context, adminToken, 'GET', path, 200);
  assert.deepEqual(after, { ...before, deployment: { ...before.deployment, enabled: false } });

  nextStep('verify fresh admission is denied and repeated revoke has one durable audit entry');
  const request = runRequest(deploymentId);
  const response = await context.request.post(`${projectApi}/runs`, { headers: { Authorization: adminToken }, data: request });
  assert.equal(response.status(), 403);
  assert.equal((await response.json()).code, 'deployment_disabled');
  await api(context, adminToken, 'GET', `${projectApi}/runs/${request.runId}`, 404);
  await api(context, adminToken, 'POST', `${path}/revoke`, 204);
  assert.deepEqual(await api(context, adminToken, 'GET', path, 200), after);
  const audit = await api(context, adminToken, 'GET', `${projectApi}/audit?limit=100`, 200);
  assert.equal(audit.filter(entry => entry.targetId === deploymentId && entry.action === 'deployment.revoked').length, 1);
}

async function publishApproval(page, token, projectApi, model, seconds) {
  const client = page.context();
  const bundle = await api(client, token, 'GET', `${projectApi}/catalog/examples/refund-parallel-approval`, 200);
  if (seconds) {
    bundle.workflow.version += 1;
    bundle.workflow.nodes.find(node => node.id === gateId).approvalTimeoutSeconds = seconds;
  }
  const published = await api(client, token, 'POST', `${projectApi}/workflows/publish`, 200,
    { ...bundle, provider: 'mock', modelVersionId: model.id });
  return published.deploymentId;
}

function runRequest(deploymentId) {
  return { runId: randomUUID(), deploymentId, budgetUsd: 0.05, input: { orderId: 'ORD-1001' } };
}

async function openRun(page, token, projectApi, deploymentId) {
  const request = runRequest(deploymentId);
  const path = `${projectApi}/runs/${request.runId}`;
  await api(page.context(), token, 'POST', `${projectApi}/runs`, 202, request);
  await openExecution(page, 'Runs', path);
  await approvalRow(page).getByText('pending', { exact: true }).waitFor({ timeout: 45_000 });
  return path;
}

async function openExecution(page, list, path) {
  await page.getByRole('navigation', { name: 'Console navigation' }).getByRole('link', { name: list, exact: true }).click();
  await heading(page, list);
  await page.getByRole('main').locator(`a[href="/console${path.slice(3)}"]`).click();
}

function approvalRow(page) {
  return page.getByRole('region', { name: 'Approval gates table' }).getByRole('row').filter({
    has: page.getByRole('rowheader', { name: gateId, exact: true }),
  });
}

function decisionPath(run) { return `${run}/approvals/${gateId}/decision`; }

async function loseDecisionResponse(page, run, action, commit) {
  const url = new URL(decisionPath(run), page.url()).href;
  let command;
  let status;
  let responseLost = false;
  await page.route(url, async route => {
    command = route.request().postDataJSON();
    if (commit) status = (await route.fetch({ maxRetries: 0 })).status();
    responseLost = true;
    await route.abort('failed');
  }, { times: 1 });
  const refreshed = page.waitForResponse(response =>
    responseLost && new URL(response.url()).pathname === `${run}/approvals` && response.ok());
  await approvalRow(page).getByRole('button', { name: action, exact: true }).click();
  await refreshed;
  if (commit) assert.equal(status, 204);
  assert.equal(command.decision, action.toLowerCase());
  assert.match(command.commandId, /^[\da-f-]{36}$/);
  return command;
}

async function checkGate(page, token, run, decision, commandId) {
  const row = approvalRow(page);
  await row.getByText('decided', { exact: true }).waitFor({ timeout: 45_000 });
  await row.getByRole('cell', { name: decision, exact: true }).waitFor();
  const [gate] = await api(page.context(), token, 'GET', `${run}/approvals`, 200);
  assert.deepEqual(gate, { nodeId: gateId, decision, commandId, state: 'decided', deadline: gate.deadline });
  assert.ok(Number.isFinite(Date.parse(gate.deadline)));
  return gate;
}

async function checkOutcome(page, token, run, outcome) {
  const context = page.context();
  const deadline = Date.now() + 30_000;
  while (Date.now() < deadline) {
    const snapshot = await api(context, token, 'GET', run, 200);
    if (snapshot.result) {
      assert.equal(snapshot.status, 'completed');
      assert.equal(snapshot.result.outcome, outcome);
      return;
    }
    await new Promise(resolve => setTimeout(resolve, 250));
  }
  assert.fail(`No durable workflow outcome for ${outcome}`);
}
