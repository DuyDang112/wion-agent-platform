import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { api, heading } from './console-smoke-client.mjs';

export async function exerciseProjectGovernance({ page, adminToken, projectApi, subject, memberToken, nextStep }) {
  const client = page.context();
  const governance = `${projectApi}/governance`;
  const roles = `${governance}/roles`;
  const accounts = `${governance}/service-accounts`;
  const settings = `${projectApi}/settings`;

  nextStep('custom roles preserve edits across a revision conflict');
  await openSection(page, 'Project roles');
  await page.getByRole('button', { name: 'Create role', exact: true }).click();
  await page.getByLabel('Role name', { exact: true }).fill('Automation reader');
  await page.getByRole('checkbox', { name: 'read', exact: true }).check();
  await page.getByRole('button', { name: 'Save custom role' }).click();
  await page.getByText('Role saved.', { exact: true }).waitFor();
  const [role] = await api(client, adminToken, 'GET', roles, 200);
  assert.deepEqual(role.permissions, ['read']);
  assert.equal(role.revision, 1);

  await page.getByRole('button', { name: 'Edit role', exact: true }).click();
  await page.getByLabel('Role name', { exact: true }).fill('Automation reviewer');
  await api(client, adminToken, 'PUT', `${roles}/${role.id}`, 200, {
    name: 'Changed elsewhere', permissions: ['read', 'operate'], expectedRevision: 1,
  });
  await page.getByRole('button', { name: 'Save custom role' }).click();
  await page.getByText('Saved revision 2 · Changed elsewhere · read, operate', { exact: true }).waitFor();
  assert.equal(await page.getByLabel('Role name', { exact: true }).inputValue(), 'Automation reviewer');
  await page.getByRole('button', { name: 'Use saved revision' }).click();
  await page.getByRole('button', { name: 'Save custom role' }).click();
  await page.getByText('Role saved.', { exact: true }).waitFor();
  const [saved] = await api(client, adminToken, 'GET', roles, 200);
  assert.equal(saved.revision, 3);
  assert.deepEqual(saved.permissions, ['read']);

  nextStep('grant and remove the custom role for a known subject');
  await page.getByRole('button', { name: 'Bind subject' }).click();
  await page.getByLabel('Subject', { exact: true }).fill(subject);
  await page.getByLabel('Custom role', { exact: true }).selectOption(role.id);
  await page.getByRole('button', { name: 'Save role binding' }).click();
  await page.getByText('Role binding saved.', { exact: true }).waitFor();
  const granted = await api(client, memberToken, 'GET', `${projectApi}/access`, 200);
  assert.equal(granted.read, true);
  assert.equal(granted.admin, false);
  await api(client, memberToken, 'GET', roles, 403);
  await page.getByRole('button', { name: 'Unbind', exact: true }).click();
  await page.getByRole('button', { name: 'Confirm unbind' }).click();
  await page.getByText('Role binding removed.', { exact: true }).waitFor();
  await api(client, memberToken, 'GET', `${projectApi}/access`, 403);

  nextStep('issue, rotate and revoke a service account token');
  await openSection(page, 'Service accounts');
  await page.getByRole('button', { name: 'Create service account' }).click();
  await page.getByLabel('Account name', { exact: true }).fill('Fixture automation');
  await page.getByLabel('Custom role', { exact: true }).selectOption(role.id);
  const issuance = page.waitForResponse(response => new URL(response.url()).pathname === accounts && response.request().method() === 'POST');
  await page.getByRole('button', { name: 'Issue account token' }).click();
  const issued = await issuance;
  assert.equal(issued.status(), 200);
  assert.equal(issued.headers()['cache-control'], 'no-store');
  const token = page.getByLabel('Token', { exact: true });
  await token.waitFor();
  const initial = await token.inputValue();
  assert.ok(initial.length > 20, 'Issuance must display a usable token');
  assert.ok(!(await page.evaluate(secret => JSON.stringify([localStorage, sessionStorage]).includes(secret), initial)),
    'The issued token must stay out of browser storage');
  await api(client, `Bearer ${initial}`, 'GET', settings, 200);
  await api(client, `Bearer ${initial}`, 'GET', accounts, 403);
  const [account] = await api(client, adminToken, 'GET', accounts, 200);
  assert.equal(account.revision, 1);
  assert.equal(Object.hasOwn(account, 'token'), false);
  await page.getByRole('button', { name: 'Dismiss token' }).click();
  await token.waitFor({ state: 'detached' });

  await page.getByRole('button', { name: 'Rotate token' }).click();
  await page.getByRole('button', { name: 'Confirm rotation' }).click();
  await token.waitFor();
  const rotated = await token.inputValue();
  assert.ok(rotated.length > 20 && rotated !== initial, 'Rotation must display a distinct usable token');
  await api(client, `Bearer ${initial}`, 'GET', settings, 401);
  await api(client, `Bearer ${rotated}`, 'GET', settings, 200);
  await openSection(page, 'Project roles');
  await openSection(page, 'Service accounts');
  await page.getByText('Enabled · Revision 2', { exact: true }).waitFor();
  assert.equal(await token.count(), 0);

  await page.getByRole('button', { name: 'Revoke account' }).click();
  await page.getByRole('button', { name: 'Confirm revocation' }).click();
  await page.getByText('Revoked · Revision 3', { exact: true }).waitFor();
  await api(client, `Bearer ${rotated}`, 'GET', settings, 401);
  assert.equal(await token.count(), 0);
}

export async function exerciseProjectSettings({ page, adminToken, orgApi, projectApi, admission, nextStep }) {
  nextStep('pause and reopen admission through revisioned Project Settings');
  const client = page.context();
  const settings = `${projectApi}/settings`;
  const runs = `${projectApi}/runs`;
  await page.getByRole('navigation', { name: 'Console navigation' }).getByRole('link', { name: 'Workspaces' }).click();
  await heading(page, 'Workspaces');
  const main = page.getByRole('main');
  await main.locator(`a[href="/console${orgApi.slice(3)}"]`).click();
  await main.locator(`a[href="/console${projectApi.slice(3)}"]`).click();
  await openSection(page, 'Project settings');

  const allow = page.getByRole('checkbox', { name: 'Allow new runs' });
  const save = page.getByRole('button', { name: 'Save settings' });
  await allow.uncheck();
  const before = await api(client, adminToken, 'GET', settings, 200);
  const maxActiveRuns = before.maxActiveRuns === 1 ? 2 : before.maxActiveRuns - 1;
  await api(client, adminToken, 'PUT', settings, 200, { ...before, maxActiveRuns });
  await save.click();
  await page.getByRole('region', { name: 'Saved settings' }).waitFor();
  assert.equal(await allow.isChecked(), false);
  await page.getByRole('button', { name: 'Keep my changes' }).click();
  await save.click();
  await page.getByText(`Settings saved at revision ${before.revision + 2}.`, { exact: true }).waitFor();
  const paused = await api(client, adminToken, 'GET', settings, 200);
  assert.equal(paused.maxActiveRuns, maxActiveRuns);
  assert.equal(paused.admissionsEnabled, false);

  const fresh = { ...admission, runId: randomUUID() };
  await api(client, adminToken, 'POST', runs, 403, fresh);
  await api(client, adminToken, 'GET', `${runs}/${fresh.runId}`, 404);
  await api(client, adminToken, 'POST', runs, 202, admission);

  await allow.check();
  await save.click();
  await page.getByText(`Settings saved at revision ${before.revision + 3}.`, { exact: true }).waitFor();
  await api(client, adminToken, 'POST', runs, 202, fresh);
  await api(client, adminToken, 'GET', `${runs}/${fresh.runId}`, 200);
}

async function openSection(page, name) {
  await page.getByRole('link', { name, exact: true }).click();
  await heading(page, name);
}
