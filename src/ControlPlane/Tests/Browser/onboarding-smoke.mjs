import assert from 'node:assert/strict';
import { api, heading } from './console-smoke-client.mjs';

export async function exerciseOnboarding({ browser, base, page, adminToken, editorSubject, memberSubject, signIn, watch, nextStep, fixture }) {
  nextStep('create, rename and add an organization member');
  const orgName = `Onboarding ${fixture}`;
  const org = await createWorkspace(page, '/v1/organizations', 'organization', orgName);
  const orgApi = `/v1/organizations/${org}`;
  const orgRoute = `/console/organizations/${org}`;
  assert.equal(new URL(page.url()).pathname, orgRoute);
  await rename(page, 'organization', `${orgName} renamed`);
  await heading(page, `${orgName} renamed`);

  await page.getByRole('link', { name: 'Organization members', exact: true }).click();
  await heading(page, 'Organization members');
  await assign(page, memberSubject, 'member');
  const ordinaryMember = row(page, memberSubject);
  await ordinaryMember.getByRole('cell', { name: 'member', exact: true }).waitFor();
  await remove(page, ordinaryMember);
  await ordinaryMember.waitFor({ state: 'detached' });

  const profile = await api(page.context(), adminToken, 'GET', '/v1/access', 200);
  const administrator = row(page, profile.subject);
  await remove(page, administrator);
  await page.getByRole('alert').getByText('An organization must keep at least one administrator.').waitFor();
  await page.getByRole('button', { name: 'Cancel', exact: true }).click();
  const members = await api(page.context(), adminToken, 'GET', `${orgApi}/members`, 200);
  assert.deepEqual(members, [{ subject: profile.subject, role: 'admin' }]);
  await page.getByRole('link', { name: 'Projects', exact: true }).click();

  nextStep('create projects and resolve a stale name');
  const alphaName = `Primary ${fixture}`;
  const alpha = await createWorkspace(page, `${orgApi}/projects`, 'project', alphaName);
  const alphaApi = `${orgApi}/projects/${alpha}`;
  const alphaRoute = `${orgRoute}/projects/${alpha}`;
  assert.equal(new URL(page.url()).pathname, alphaRoute);
  await page.getByRole('button', { name: 'Rename project', exact: true }).click();
  const draftName = `${alphaName} renamed`;
  await page.getByLabel('Project name').fill(draftName);
  const competingName = `${alphaName} updated elsewhere`;
  await api(page.context(), adminToken, 'PUT', alphaApi, 204, { name: competingName, expectedName: alphaName });
  await page.getByRole('button', { name: 'Save name', exact: true }).click();
  await page.getByText(competingName, { exact: true }).waitFor();
  assert.equal(await page.getByLabel('Project name').inputValue(), draftName);
  await page.getByRole('button', { name: 'Use current name as baseline' }).click();
  await page.getByRole('button', { name: 'Save name', exact: true }).click();
  await heading(page, draftName);
  await page.getByRole('link', { name: 'Projects', exact: true }).click();

  const beta = await recoverCreation(page, `${base.origin}${orgApi}/projects`, `Sibling ${fixture}`);
  const betaApi = `${orgApi}/projects/${beta}`;
  await page.getByRole('link', { name: 'Projects', exact: true }).click();
  await page.getByRole('link', { name: new RegExp(draftName) }).click();

  nextStep('grant, change and revoke project membership');
  await page.getByRole('link', { name: 'Project members', exact: true }).click();
  await assign(page, editorSubject, 'reader');
  const editorRow = row(page, editorSubject);
  await editorRow.getByRole('cell', { name: 'reader', exact: true }).waitFor();
  await editorRow.getByRole('button', { name: 'Change role' }).click();
  assert.equal(await page.getByLabel('Role', { exact: true }).inputValue(), 'reader');
  await page.getByLabel('Role', { exact: true }).selectOption('admin');
  await page.getByRole('button', { name: 'Save membership' }).click();
  await editorRow.getByRole('cell', { name: 'admin', exact: true }).waitFor();

  const editor = await browser.newContext({ baseURL: base.origin });
  let editorToken;
  try {
    const editorPage = await editor.newPage();
    watch(editorPage);
    editorToken = await signIn(editorPage, `${alphaRoute}/members`);
    await heading(editorPage, 'Project members');
    await editorPage.getByRole('button', { name: 'Assign membership', exact: true }).waitFor();
    assert.equal(new URL(editorPage.url()).pathname, `${alphaRoute}/members`);
    assert.equal(await editorPage.getByRole('link', { name: 'Organization members', exact: true }).count(), 0);
    for (const path of [`${orgApi}/members`, `${betaApi}/members`]) {
      await api(editor, editorToken, 'GET', path, 403);
      await api(editor, editorToken, 'PUT', path, 403, { subject: memberSubject, role: 'admin' });
    }
    // Use same-origin router links to keep the in-memory session alive.
    await editorPage.getByRole('link', { name: 'Projects', exact: true }).click();
    await heading(editorPage, `${orgName} renamed`);
    assert.equal(await editorPage.getByRole('button', { name: 'Rename organization', exact: true }).count(), 0);
    assert.equal(await editorPage.getByRole('button', { name: 'Create project', exact: true }).count(), 0);
    await editorPage.getByRole('link', { name: new RegExp(draftName) }).click();
    await editorPage.getByRole('link', { name: 'Project members', exact: true }).click();
    await editorPage.getByRole('button', { name: 'Assign membership', exact: true }).waitFor();

    await remove(page, editorRow);
    await editorRow.waitFor({ state: 'detached' });
    await editorPage.getByRole('button', { name: 'Refresh workspace' }).click();
    await heading(editorPage, 'Access unavailable');
    assert.equal(await editorPage.getByRole('button', { name: 'Assign membership', exact: true }).count(), 0);
  } finally {
    await editor.close();
  }
  return { orgApi, projectApi: alphaApi, siblingApi: betaApi, memberToken: editorToken };
}

async function createWorkspace(page, path, kind, name) {
  const action = `Create ${kind}`;
  await page.getByRole('button', { name: action, exact: true }).click();
  const form = page.getByRole('form', { name: action, exact: true });
  await form.getByLabel(kind === 'project' ? 'Project name' : 'Organization name').fill(name);
  await form.getByLabel('Initial budget (USD)').fill(kind === 'project' ? '25' : '100');
  const created = page.waitForResponse(response => new URL(response.url()).pathname === path && response.request().method() === 'POST');
  await form.getByRole('button', { name: action, exact: true }).click();
  const response = await created;
  assert.equal(response.status(), 201);
  await heading(page, name);
  return (await response.json()).id;
}

async function recoverCreation(page, endpoint, name) {
  const attempts = [];
  let committedStatus;
  await page.route(endpoint, async route => {
    if (route.request().method() !== 'POST') return route.continue();
    attempts.push(route.request().postDataJSON());
    if (attempts.length === 2) committedStatus = (await route.fetch()).status();
    await route.abort();
  });
  try {
    await page.getByRole('button', { name: 'Create project', exact: true }).click();
    const form = page.getByRole('form', { name: 'Create project' });
    await form.getByLabel('Project name').fill(name);
    await form.getByLabel('Initial budget (USD)').fill('25');
    await form.getByRole('button', { name: 'Create project' }).click();
    await form.getByRole('button', { name: 'Retry same creation' }).click();
    await heading(page, name);
    assert.equal(committedStatus, 201);
    assert.equal(attempts.length, 2);
    assert.deepEqual(attempts[0], attempts[1]);
    assert.equal(new URL(page.url()).pathname.split('/').at(-1), attempts[0].id);
    return attempts[0].id;
  } finally {
    await page.unroute(endpoint);
  }
}

async function rename(page, kind, name) {
  await page.getByRole('button', { name: `Rename ${kind}`, exact: true }).click();
  await page.getByLabel(kind === 'project' ? 'Project name' : 'Organization name').fill(name);
  await page.getByRole('button', { name: 'Save name' }).click();
}

async function assign(page, subject, role) {
  await page.getByRole('button', { name: 'Assign membership', exact: true }).click();
  await page.getByLabel('Subject', { exact: true }).fill(subject);
  await page.getByLabel('Role', { exact: true }).selectOption(role);
  await page.getByRole('button', { name: 'Save membership' }).click();
}

function row(page, subject) {
  return page.getByRole('row').filter({ has: page.getByRole('rowheader', { name: subject, exact: true }) });
}

async function remove(page, member) {
  await member.getByRole('button', { name: 'Remove', exact: true }).click();
  await page.getByRole('button', { name: 'Confirm removal' }).click();
}
