import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { join } from 'node:path';
import { chromium } from 'playwright-core';
import { exerciseAuthoring } from './authoring-smoke.mjs';

const base = new URL(process.env.WION_CONSOLE_TEST_URL ?? 'http://127.0.0.1:8094/');
assert.equal(base.protocol, 'http:', 'The smoke test requires a disposable local Compose stack.');
assert.equal(base.hostname, '127.0.0.1', 'The smoke test creates fixtures and only targets a loopback stack.');
const seedPassword = process.env.WION_IDENTITY_SEED_PASSWORD;
assert.ok(seedPassword, 'Set WION_IDENTITY_SEED_PASSWORD for the disposable Compose stack.');
const seedUser = process.env.WION_IDENTITY_SEED_USERNAME ?? 'admin';
const fixture = randomUUID().slice(0, 8);
const browser = await chromium.launch({
  ...(process.env.WION_CONSOLE_TEST_BROWSER ? { executablePath: process.env.WION_CONSOLE_TEST_BROWSER } : {}),
});

let step = 'start browser';
try {
  const admin = await browser.newContext({ baseURL: base.origin, viewport: { width: 1440, height: 960 } });
  const reader = await browser.newContext({ baseURL: base.origin, viewport: { width: 390, height: 844 } });
  const adminPage = await admin.newPage();
  const readerPage = await reader.newPage();
  const failures = [];
  for (const page of [adminPage, readerPage]) {
    page.on('pageerror', () => failures.push('Unhandled browser error'));
    page.on('console', message => {
      if (/content security policy/i.test(message.text())) failures.push('Content Security Policy violation');
    });
  }

  step = 'same-origin routing and admin login';
  const landing = await admin.request.get('/console/welcome');
  assert.equal(landing.status(), 200);
  assert.match(landing.headers()['content-security-policy'], /script-src 'self'/);
  assert.equal(landing.headers()['cache-control'], 'no-store');
  assert.equal((await admin.request.get('/console/missing.js')).status(), 404);
  assert.equal((await admin.request.get('/connect/introspect')).status(), 404);
  const adminToken = await signIn(adminPage, '/console/', seedUser, seedPassword);
  await heading(adminPage, 'Workspaces');
  await adminPage.getByRole('link', { name: 'Model catalog' }).waitFor();
  await adminPage.getByRole('link', { name: 'Identity' }).waitFor();
  const adminInfo = await api(admin, adminToken, 'GET', '/v1/access', 200);
  assert.equal(adminInfo.platformAdmin, true);
  assert.equal(await adminPage.evaluate(() => localStorage.length), 0);

  step = 'read platform catalog as a platform administrator';
  const models = adminPage.waitForResponse(response => new URL(response.url()).pathname === '/v1/platform/model-versions' && response.ok());
  await adminPage.getByRole('link', { name: 'Model catalog' }).click();
  await heading(adminPage, 'Model catalog');
  assert.ok(Array.isArray(await (await models).json()));
  await adminPage.getByRole('navigation', { name: 'Console navigation' }).getByRole('link', { name: 'Workspaces' }).click();
  await heading(adminPage, 'Workspaces');

  step = 'create disposable tenants, projects and a reader';
  const org = randomUUID();
  const siblingOrg = randomUUID();
  const alpha = randomUUID();
  const beta = randomUUID();
  const sibling = randomUUID();
  const orgName = `Console ${fixture}`;
  const alphaName = `Alpha ${fixture}`;
  const betaName = `Beta ${fixture}`;
  const readerName = `console-reader-${fixture}`;
  const readerPassword = `${randomUUID()}-Reader1!`;
  const created = await api(admin, adminToken, 'POST', '/v1/identity/users', 200, { username: readerName, password: readerPassword });
  await api(admin, adminToken, 'POST', '/v1/organizations', 201, { id: org, name: orgName, budgetUsd: 100 });
  await api(admin, adminToken, 'POST', '/v1/organizations', 201, { id: siblingOrg, name: `Sibling ${fixture}`, budgetUsd: 100 });
  const orgApi = `/v1/organizations/${org}`;
  const alphaApi = `${orgApi}/projects/${alpha}`;
  const betaApi = `${orgApi}/projects/${beta}`;
  const siblingApi = `/v1/organizations/${siblingOrg}/projects/${sibling}`;
  for (const [path, id, name] of [[orgApi, alpha, alphaName], [orgApi, beta, betaName], [`/v1/organizations/${siblingOrg}`, sibling, 'Sibling project']]) {
    await api(admin, adminToken, 'POST', `${path}/projects`, 201, { id, name, budgetUsd: 25 });
  }
  await api(admin, adminToken, 'PUT', `${alphaApi}/members`, 204, { subject: created.subject, role: 'reader' });

  step = 'browse desktop workspace and switch project';
  await adminPage.getByRole('button', { name: 'Refresh workspace' }).click();
  await adminPage.getByRole('link', { name: new RegExp(orgName) }).click();
  await heading(adminPage, orgName);
  await adminPage.getByRole('link', { name: new RegExp(alphaName) }).click();
  await heading(adminPage, alphaName);
  await adminPage.getByRole('heading', { name: 'Project budget' }).waitFor();
  await adminPage.getByRole('link', { name: 'Operations', exact: true }).click();
  await heading(adminPage, 'Operations');
  await adminPage.getByRole('heading', { name: 'Pending commands' }).waitFor();
  await adminPage.getByRole('link', { name: 'Projects', exact: true }).click();
  await adminPage.getByRole('link', { name: new RegExp(betaName) }).click();
  await heading(adminPage, betaName);
  await adminPage.getByRole('heading', { name: 'Project budget' }).waitFor();
  assert.equal(await adminPage.getByRole('heading', { name: alphaName, exact: true }).count(), 0);
  if (process.env.WION_CONSOLE_TEST_SCREENSHOTS) {
    await adminPage.screenshot({ path: join(process.env.WION_CONSOLE_TEST_SCREENSHOTS, 'console-desktop.png') });
  }

  step = 'ordinary reader login, deep link and cross-tenant isolation';
  const alphaRoute = `/console/organizations/${org}/projects/${alpha}`;
  const readerToken = await signIn(readerPage, alphaRoute, readerName, readerPassword);
  await heading(readerPage, alphaName);
  assert.equal(new URL(readerPage.url()).pathname, alphaRoute);
  await readerPage.getByRole('heading', { name: 'Project budget' }).waitFor();
  assert.ok(await readerPage.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
  if (process.env.WION_CONSOLE_TEST_SCREENSHOTS) {
    await readerPage.screenshot({ path: join(process.env.WION_CONSOLE_TEST_SCREENSHOTS, 'console-mobile.png') });
  }
  await readerPage.getByRole('button', { name: 'Toggle navigation' }).click();
  assert.equal(await readerPage.getByRole('link', { name: 'Operations', exact: true }).count(), 0);
  assert.equal(await readerPage.getByRole('link', { name: 'Model catalog' }).count(), 0);
  assert.equal(await readerPage.getByRole('link', { name: 'Identity', exact: true }).count(), 0);
  const readerAccess = await api(reader, readerToken, 'GET', `${alphaApi}/access`, 200);
  assert.equal(readerAccess.read, true);
  assert.equal(readerAccess.operate, false);
  await api(reader, readerToken, 'GET', `${betaApi}/access`, 403);
  await api(reader, readerToken, 'GET', `${siblingApi}/access`, 403);
  await api(reader, readerToken, 'GET', '/v1/platform/model-versions', 403);

  step = 'live membership change and revocation';
  await api(admin, adminToken, 'PUT', `${alphaApi}/members`, 204, { subject: created.subject, role: 'operator' });
  await readerPage.getByRole('button', { name: 'Refresh workspace' }).click();
  await readerPage.getByRole('link', { name: 'Operations', exact: true }).click();
  await heading(readerPage, 'Operations');
  await readerPage.getByRole('heading', { name: 'Pending commands' }).waitFor();
  await api(admin, adminToken, 'PUT', `${alphaApi}/members`, 204, { subject: created.subject, role: null });
  await readerPage.getByRole('button', { name: 'Refresh workspace' }).click();
  await heading(readerPage, 'Access unavailable');
  assert.equal(await readerPage.getByRole('heading', { name: 'Pending commands' }).count(), 0);

  step = 'live identity session revocation';
  await api(admin, adminToken, 'POST', `/v1/identity/users/${created.subject}/revoke-sessions`, 204);
  await readerPage.getByRole('button', { name: 'Refresh workspace' }).click();
  await heading(readerPage, 'Sign in to the console');
  assert.match(readerPage.url(), /\/console\/welcome\?reason=session/);

  await exerciseAuthoring({ browser, base, admin, adminToken, orgApi, projectApi: betaApi, fixture, api, heading, signIn,
    failures, nextStep: name => { step = name; } });

  step = 'CSRF-protected browser logout';
  await adminPage.getByRole('link', { name: 'Sign out', exact: true }).click();
  await heading(adminPage, 'Sign out of WionAgent');
  await adminPage.getByRole('button', { name: 'Sign out', exact: true }).click();
  await heading(adminPage, 'Sign in to the console');
  await api(admin, adminToken, 'GET', '/v1/access', 401);
  assert.deepEqual(failures, []);

  console.log('Console browser smoke passed: OIDC, scope and revocation, YAML and drafts, exact publication, admission recovery, receipts, accepted output and ledger.');
} catch (error) {
  console.error(`Console smoke failed during ${step} (${error.name}).`);
  if (error.code === 'ERR_ASSERTION') console.error(error.message);
  const location = error.stack?.match(/(?:authoring|console)-smoke\.mjs:\d+:\d+/)?.[0];
  if (location) console.error(location);
  process.exitCode = 1;
} finally {
  await browser.close();
}

async function heading(page, name) {
  await page.getByRole('heading', { name, exact: true }).waitFor({ timeout: 20_000 });
}

async function signIn(page, path, username, password) {
  await page.goto(path);
  await page.getByRole('button', { name: 'Continue to sign in' }).click();
  await page.getByLabel('Username', { exact: true }).fill(username);
  await page.getByLabel('Password', { exact: true }).fill(password);
  const profile = page.waitForResponse(response => new URL(response.url()).pathname === '/v1/access' && response.ok());
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  const token = await (await profile).request().headerValue('authorization');
  assert.ok(token?.startsWith('Bearer '), 'Browser sent a bearer access token to the Control Plane.');
  return token;
}

async function api(context, token, method, path, status, data) {
  const response = await context.request.fetch(path, { method, headers: { Authorization: token }, data });
  assert.equal(response.status(), status, `${method} ${path} returned an unexpected status`);
  return status === 200 ? response.json() : undefined;
}
