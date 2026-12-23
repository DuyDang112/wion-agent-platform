import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { api, heading } from './console-smoke-client.mjs';

export async function exerciseEmptyReconciliation(page) {
  await page.getByRole('navigation', { name: 'Console navigation' }).getByRole('link', { name: 'Operations' }).click();
  await enterReconciliation(page);
  await page.getByText('No model holds in this list.', { exact: true }).waitFor();
  await page.getByText('No tool outcomes in this list.', { exact: true }).waitFor();
}

export async function exerciseReconciliation({ admin, adminToken, signInReader, nextStep }) {
  const path = process.env.WION_TEST_RECONCILIATION_FIXTURE;
  if (!path) return;
  const fixture = JSON.parse(await readFile(path, 'utf8'));
  const { projectApi, modelRun, callId, toolRun, priorMonth } = fixture;
  const root = `${projectApi}/reconciliation`;
  const modelPath = `${projectApi}/runs/${modelRun}`;
  const toolPath = `${projectApi}/runs/${toolRun}`;
  const ledgerPath = `${projectApi}/finops/runs/${modelRun}/ledger`;
  const modelCommand = `${root}/runs/${modelRun}/models/${callId}`;
  const toolCommand = `${root}/runs/${toolRun}/tools/record`;

  nextStep('open the operator-only reconciliation deep link as a project reader');
  const member = await signInReader(root, projectApi);
  const { page, token } = member;
  const browserApi = page.context();
  try {
    await heading(page, 'Access unavailable');
    assert.equal(new URL(page.url()).pathname, `/console${root.slice(3)}`);
    await api(browserApi, token, 'GET', `${root}/models`, 403);
    await api(browserApi, token, 'GET', `${root}/tools`, 403);
    await member.setRole('operator');
    await page.getByRole('button', { name: 'Refresh workspace' }).click();
    await heading(page, 'Reconciliation');
    await page.getByRole('main').getByRole('link', { name: 'Operations', exact: true }).click();
    await enterReconciliation(page);

    nextStep('settle a prior UTC month model hold after losing the request before commit');
    const pending = page.getByRole('region', { name: 'Pending model calls', exact: true });
    const model = pending.getByRole('row').filter({ has: page.getByRole('rowheader', { name: callId, exact: true }) });
    await model.getByRole('cell', { name: 'pending', exact: true }).waitFor();
    const claim = await model.locator('time').getAttribute('datetime');
    assert.equal(new Date(claim).toISOString().slice(0, 7), priorMonth.slice(0, 7));
    const before = await monthlyBalances(admin, adminToken, fixture);
    const holding = await api(admin, adminToken, 'GET', modelPath, 200);
    await model.getByRole('button', { name: 'Review usage' }).click();
    const form = pending.getByRole('form', { name: 'Model settlement' });
    await form.getByLabel('Input tokens', { exact: true }).fill('100');
    await form.getByLabel('Output tokens', { exact: true }).fill('20');
    await form.getByLabel('Cached input tokens', { exact: true }).fill('0');
    await form.getByLabel('Evidence ID').fill('synthetic-verified-usage');
    const modelProof = await loseResponse(page, modelCommand, `${root}/models`, false,
      () => form.getByRole('button', { name: 'Settle usage' }).click());
    assert.deepEqual(modelProof, { inputTokens: 100, outputTokens: 20, cachedTokens: 0, evidenceId: 'synthetic-verified-usage' });
    await pending.getByText(/The item is still listed/).waitFor();
    await retry(page, pending, modelCommand, modelProof);
    await pending.getByText('Model usage settled.', { exact: true }).waitFor();
    await model.waitFor({ state: 'detached' });
    await api(admin, adminToken, 'POST', modelCommand, 409, { ...modelProof, evidenceId: 'different-evidence' });
    const afterRun = await api(admin, adminToken, 'GET', modelPath, 200);
    assert.equal(afterRun.modelCalls, holding.modelCalls);
    assert.equal(afterRun.status, 'needs_reconciliation');
    assert.equal(afterRun.reserved, 0);
    const ledger = await api(admin, adminToken, 'GET', ledgerPath, 200);
    const entries = ledger.filter(row => row.callId === callId && row.eventType === 'reconcile');
    assert.equal(entries.length, 1);
    const [entry] = entries;
    assert.equal(quanta(entry.reservedDelta), -quanta(holding.reserved));
    assert.ok(entry.spentDelta > 0);
    assertBalances(before, await monthlyBalances(admin, adminToken, fixture), entry);
    await pending.getByRole('link', { name: 'Review run ledger' }).click();
    await checkRunSection(page, 'usage-ledger', 'Usage ledger', 'reconcile');
    await page.goBack();
    await heading(page, 'Reconciliation');

    nextStep('recover a committed tool attestation from a lost browser response');
    const tools = page.getByRole('region', { name: 'Tool outcomes to reconcile', exact: true });
    const row = tools.getByRole('row').filter({ has: page.getByRole('link', { name: toolRun, exact: true }) });
    await row.getByText('unknown', { exact: true }).waitFor();
    const receipts = await api(admin, adminToken, 'GET', `${toolPath}/tools`, 200);
    await row.getByRole('button', { name: 'Review outcome' }).click();
    const attestation = tools.getByRole('form', { name: 'Tool attestation' });
    await attestation.getByLabel('Outcome').selectOption('confirmed_effect');
    await attestation.getByLabel('Evidence ID').fill('synthetic-confirmed-effect');
    const toolProof = await loseResponse(page, toolCommand, `${root}/tools`, true,
      () => attestation.getByRole('button', { name: 'Record attestation' }).click());
    await tools.getByText(/The item is absent from this bounded list/).waitFor();
    await retry(page, tools, toolCommand, toolProof);
    await tools.getByText('Tool attestation recorded.', { exact: true }).waitFor();
    await api(admin, adminToken, 'POST', toolCommand, 409, { ...toolProof, outcome: 'no_effect' });
    assert.deepEqual(await api(admin, adminToken, 'GET', `${toolPath}/tools`, 200),
      receipts.map(receipt => receipt.nodeId === 'record' ? { ...receipt, reconciledOutcome: 'confirmed_effect' } : receipt));
    assert.equal((await api(admin, adminToken, 'GET', toolPath, 200)).status, 'needs_reconciliation');
    await tools.getByRole('link', { name: 'Review tool receipt' }).click();
    await checkRunSection(page, 'tool-receipts', 'Tool receipts', 'confirmed_effect');
  } finally {
    await browserApi.close();
    await member.setRole(null);
  }
}

async function enterReconciliation(page) {
  await heading(page, 'Operations');
  await page.getByRole('link', { name: 'Open reconciliation' }).click();
  await heading(page, 'Reconciliation');
}

async function loseResponse(page, command, read, commit, submit) {
  let payload;
  let status;
  let interrupted = false;
  await page.route(new URL(command, page.url()).href, async route => {
    payload = route.request().postDataJSON();
    if (commit) status = (await route.fetch({ maxRetries: 0 })).status();
    interrupted = true;
    await route.abort('failed');
  }, { times: 1 });
  const refreshed = page.waitForResponse(response => interrupted && response.ok() && new URL(response.url()).pathname === read);
  await submit();
  await refreshed;
  if (commit) assert.equal(status, 204);
  return payload;
}

async function retry(page, queue, path, original) {
  const reply = page.waitForResponse(response =>
    new URL(response.url()).pathname === path && response.request().method() === 'POST');
  await queue.getByRole('button', { name: 'Retry same submission' }).click();
  const response = await reply;
  assert.equal(response.status(), 204);
  assert.deepEqual(response.request().postDataJSON(), original);
}

async function checkRunSection(page, fragment, label, outcome) {
  const section = page.getByRole('region', { name: label, exact: true });
  await section.getByText(outcome, { exact: true }).waitFor();
  assert.equal(new URL(page.url()).hash, `#${fragment}`);
  assert.equal(await section.evaluate(element => element === document.activeElement), true);
}

async function monthlyBalances(admin, token, { projectApi, priorMonth, currentMonth }) {
  const organization = projectApi.split('/projects/')[0];
  return Promise.all([`${organization}/budget/monthly`, `${projectApi}/finops/monthly`].map(async path => ({
    prior: await api(admin, token, 'GET', `${path}?month=${priorMonth}`, 200),
    current: await api(admin, token, 'GET', `${path}?month=${currentMonth}`, 200),
  })));
}

function quanta(usd) { return Math.round(usd * 1e8); }

function assertBalances(before, after, entry) {
  for (const [scope, snapshot] of before.entries()) {
    assert.deepEqual(after[scope].current, snapshot.current);
    assert.equal(quanta(after[scope].prior.reservedUsd), quanta(snapshot.prior.reservedUsd) + quanta(entry.reservedDelta));
    assert.equal(quanta(after[scope].prior.spentUsd), quanta(snapshot.prior.spentUsd) + quanta(entry.spentDelta));
  }
}
