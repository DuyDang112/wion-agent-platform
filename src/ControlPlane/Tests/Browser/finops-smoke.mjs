import assert from 'node:assert/strict';
import { api, heading } from './console-smoke-client.mjs';

export async function exerciseFinOps({ page, adminToken, orgApi, projectApi, admission, localOnly, nextStep }) {
  const client = page.context();
  const run = await api(client, adminToken, 'GET', `${projectApi}/runs/${admission.runId}`, 200);
  assert.equal(run.status, localOnly ? 'accepted' : 'completed');
  const month = utcMonth();
  const projectBudget = `${projectApi}/finops/budget`;
  const projectMonthly = `${projectApi}/finops/monthly`;
  const projectTarget = projectApi.split('/').at(-1);
  const orgTarget = orgApi.split('/').at(-1);
  const actor = (await api(client, adminToken, 'GET', '/v1/access', 200)).subject;

  nextStep('project budget compares exact USD limits and preserves conflicting edits');
  await openSection(page, 'Project FinOps');
  const lifetime = page.getByRole('region', { name: 'Lifetime budget', exact: true });
  const monthly = page.getByRole('region', { name: 'Monthly budget', exact: true });
  const editLifetime = 'Edit lifetime budget';
  const editMonthly = 'Edit monthly budget';
  const baseline = await api(client, adminToken, 'GET', projectBudget, 200);
  const projectBefore = await api(client, adminToken, 'GET', `${projectApi}/audit?limit=100`, 200);

  await openEdit(lifetime, editLifetime);
  const proposed = '999999999.99999999';
  await lifetime.getByLabel('Limit (USD)', { exact: true }).fill(proposed);
  await api(client, adminToken, 'PUT', projectBudget, 204, { limitUsd: 26.12345678, expectedLimitUsd: baseline.limitUsd });
  const stale = await save(page, lifetime, projectBudget);
  assert.equal(stale.status(), 409);
  await lifetime.getByRole('alert').getByText(/budget changed/).waitFor();
  assert.equal(await lifetime.getByLabel('Limit (USD)', { exact: true }).inputValue(), proposed);
  await lifetime.getByRole('button', { name: 'Use saved budget as baseline' }).click();
  const precise = await save(page, lifetime, projectBudget);
  assert.equal(precise.status(), 204);
  assert.ok(precise.request().postData().includes(`"limitUsd":${proposed}`));
  await lifetime.getByText('999,999,999.99999999 USD', { exact: true }).waitFor();

  await openEdit(lifetime, editLifetime);
  await lifetime.getByLabel('Limit (USD)', { exact: true }).fill('27');
  const exactBaseline = await save(page, lifetime, projectBudget);
  assert.equal(exactBaseline.status(), 204);
  assert.ok(exactBaseline.request().postData().includes(`"expectedLimitUsd":${proposed}`));
  await lifetime.getByText('27.00 USD', { exact: true }).waitFor();

  nextStep('monthly cap uses the selected UTC month and its loaded revision');
  const originalMonth = await api(client, adminToken, 'GET', `${projectMonthly}?month=${month}`, 200);
  assert.ok(Math.abs(originalMonth.spentUsd - run.spent) < 1e-9);
  assert.equal(await page.getByLabel('Budget month (UTC)', { exact: true }).inputValue(), month.slice(0, 7));
  await monthly.getByText('No monthly cap', { exact: true }).waitFor();
  await openEdit(monthly, editMonthly);
  await monthly.getByRole('checkbox', { name: 'No monthly cap' }).uncheck();
  await monthly.getByLabel('Limit (USD)', { exact: true }).fill('1.23456789');
  await api(client, adminToken, 'PUT', projectMonthly, 204, {
    month, limitUsd: 2, expectedRevision: originalMonth.revision,
  });
  const staleMonth = await save(page, monthly, projectMonthly);
  assert.equal(staleMonth.status(), 409);
  assert.deepEqual(staleMonth.request().postDataJSON(), { month, limitUsd: 1.23456789, expectedRevision: originalMonth.revision });
  await monthly.getByRole('alert').getByText(/budget changed/).waitFor();
  assert.equal(await monthly.getByLabel('Limit (USD)', { exact: true }).inputValue(), '1.23456789');
  await monthly.getByRole('button', { name: 'Use saved budget as baseline' }).click();
  const monthSaved = await save(page, monthly, projectMonthly);
  assert.equal(monthSaved.status(), 204);
  assert.deepEqual(monthSaved.request().postDataJSON(), { month, limitUsd: 1.23456789, expectedRevision: originalMonth.revision + 1 });
  await monthly.getByText('1.23456789 USD', { exact: true }).waitFor();

  if (!localOnly) {
    nextStep('project caps below committed usage are denied without an audit mutation');
    await expectUsageConflict(page, lifetime, editLifetime, projectBudget);
    await expectUsageConflict(page, monthly, editMonthly, projectMonthly);
    const after = await api(client, adminToken, 'GET', `${projectMonthly}?month=${month}`, 200);
    assert.equal(after.limitUsd, 1.23456789);
    assert.equal(after.revision, originalMonth.revision + 2);
    assert.equal(after.spentUsd, originalMonth.spentUsd);
    assert.equal(after.reservedUsd, originalMonth.reservedUsd);
  }
  assert.equal((await api(client, adminToken, 'GET', projectBudget, 200)).limitUsd, 27);
  await openSection(page, 'Project audit');
  await expectAudit(page, projectTarget, actor);
  const projectAfter = await api(client, adminToken, 'GET', `${projectApi}/audit?limit=100`, 200);
  assertAuditDelta(projectBefore, projectAfter, projectTarget, 3, 2);

  nextStep('organization limits, UTC project allocation and organization audit');
  await openSection(page, 'Organization budget');
  const orgBefore = await api(client, adminToken, 'GET', `${orgApi}/audit?limit=100`, 200);
  await lifetime.getByRole('button', { name: editLifetime }).click();
  await lifetime.getByLabel('Limit (USD)', { exact: true }).fill('150.00000001');
  assert.equal((await save(page, lifetime, `${orgApi}/budget`)).status(), 204);
  await lifetime.getByText('150.00000001 USD', { exact: true }).waitFor();

  const allocation = page.getByRole('region', { name: 'Monthly costs by project table' });
  const primary = allocation.getByRole('row').filter({ has: page.getByRole('link', { name: /^Primary/ }) });
  await primary.getByRole('cell', { name: '1.23456789 USD', exact: true }).waitFor();
  await primary.getByRole('cell', { name: localOnly ? '0.00 USD' : '0.001104 USD', exact: true }).first().waitFor();
  const sibling = allocation.getByRole('row').filter({ has: page.getByRole('link', { name: /^Sibling/ }) });
  await sibling.getByRole('cell', { name: 'No monthly cap', exact: true }).waitFor();
  assert.equal(await sibling.getByRole('cell', { name: '0.00 USD', exact: true }).count(), 2);

  const future = utcMonth(1);
  const futureRead = page.waitForResponse(response => {
    const url = new URL(response.url());
    return url.pathname === `${orgApi}/budget/monthly/projects` && url.searchParams.get('month') === future && response.ok();
  });
  await page.getByLabel('Budget month (UTC)', { exact: true }).fill(future.slice(0, 7));
  await page.getByRole('button', { name: 'View month' }).click();
  await futureRead;
  await monthly.getByText('No monthly cap', { exact: true }).waitFor();
  await openEdit(monthly, editMonthly);
  await monthly.getByRole('checkbox', { name: 'No monthly cap' }).uncheck();
  await monthly.getByLabel('Limit (USD)', { exact: true }).fill('0');
  const cap = await save(page, monthly, `${orgApi}/budget/monthly`);
  assert.equal(cap.status(), 204);
  assert.deepEqual(cap.request().postDataJSON(), { month: future, limitUsd: 0, expectedRevision: 0 });
  await monthly.getByText('0.00 USD', { exact: true }).first().waitFor();
  await openEdit(monthly, editMonthly);
  assert.equal(await monthly.getByRole('checkbox', { name: 'No monthly cap' }).isChecked(), false);
  await monthly.getByRole('checkbox', { name: 'No monthly cap' }).check();
  const clear = await save(page, monthly, `${orgApi}/budget/monthly`);
  assert.equal(clear.status(), 204);
  assert.deepEqual(clear.request().postDataJSON(), { month: future, limitUsd: null, expectedRevision: 1 });
  await monthly.getByText('No monthly cap', { exact: true }).waitFor();

  await openSection(page, 'Organization audit');
  await expectAudit(page, orgTarget, actor);
  const orgAfter = await api(client, adminToken, 'GET', `${orgApi}/audit?limit=100`, 200);
  assertAuditDelta(orgBefore, orgAfter, orgTarget, 1, 2);
  assert.ok(!orgAfter.some(row => row.targetId === projectTarget && row.action.startsWith('budget.')));
}

export async function exerciseFinOpsReader({ page, token, orgApi, projectApi, siblingApi }) {
  const client = page.context();
  await page.getByRole('button', { name: 'Toggle navigation' }).click();
  assert.equal(await page.getByRole('link', { name: 'Organization budget', exact: true }).count(), 0);
  assert.equal(await page.getByRole('link', { name: 'Organization audit', exact: true }).count(), 0);
  await openSection(page, 'Project FinOps');
  await page.getByRole('region', { name: 'Monthly budget', exact: true }).getByText('No monthly cap', { exact: true }).waitFor();
  assert.equal(await page.getByRole('button', { name: /^Edit .*budget$/ }).count(), 0);
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
  await page.getByRole('button', { name: 'Toggle navigation' }).click();
  await openSection(page, 'Project audit');
  await page.getByRole('region', { name: 'Audit events table' }).waitFor();
  for (const path of [`${orgApi}/budget`, `${orgApi}/budget/monthly/projects`, `${orgApi}/audit`,
    `${siblingApi}/finops/budget`, `${siblingApi}/audit`]) {
    await api(client, token, 'GET', path, 403);
  }
  await api(client, token, 'PUT', `${projectApi}/finops/budget`, 403, { limitUsd: 1, expectedLimitUsd: 25 });
  await api(client, token, 'PUT', `${projectApi}/finops/monthly`, 403, { month: utcMonth(), limitUsd: 1, expectedRevision: 0 });
}

async function openEdit(card, name) {
  await card.getByRole('button', { name, exact: true }).click();
}

async function save(page, card, path) {
  const response = page.waitForResponse(reply => new URL(reply.url()).pathname === path && reply.request().method() === 'PUT');
  await card.getByRole('button', { name: 'Save limit', exact: true }).click();
  return response;
}

async function expectUsageConflict(page, card, edit, path) {
  await openEdit(card, edit);
  await card.getByLabel('Limit (USD)', { exact: true }).fill('0');
  assert.equal((await save(page, card, path)).status(), 409);
  await card.getByRole('alert').getByText('The limit is below spent plus reserved usage.').waitFor();
  await card.getByRole('button', { name: 'Cancel', exact: true }).click();
}

async function expectAudit(page, target, actor) {
  const table = page.getByRole('region', { name: 'Audit events table' });
  for (const action of ['budget.limit.updated', 'budget.monthly.updated']) {
    const rows = table.getByRole('row').filter({ has: page.getByRole('cell', { name: action, exact: true }) });
    await rows.filter({ hasText: target }).filter({ hasText: actor }).first().waitFor();
  }
  const next = page.getByRole('button', { name: 'Next page', exact: true });
  const firstPageRow = await table.getByRole('row').nth(1).innerText();
  await next.click();
  await page.getByText('Page 2', { exact: true }).waitFor();
  assert.notEqual(await table.getByRole('row').nth(1).innerText(), firstPageRow);
  await page.getByRole('button', { name: 'Previous page', exact: true }).click();
  await page.getByText('Page 1', { exact: true }).waitFor();
}

function assertAuditDelta(before, after, target, totalWrites, monthlyWrites) {
  const original = new Set(before.map(row => row.id));
  const events = after.filter(row => !original.has(row.id) && row.targetId === target);
  assert.equal(events.filter(row => row.action === 'budget.limit.updated').length, totalWrites);
  assert.equal(events.filter(row => row.action === 'budget.monthly.updated').length, monthlyWrites);
}

async function openSection(page, name) {
  await page.getByRole('link', { name, exact: true }).click();
  await heading(page, name);
}

function utcMonth(offset = 0) {
  const now = new Date();
  return new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() + offset, 1)).toISOString().slice(0, 10);
}
