import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { chromium } from './browser.mjs';
import { exerciseDeploymentRevocation } from './approval-revocation-smoke.mjs';
import { exerciseAuthoring, exerciseModelPickerPagination } from './authoring-smoke.mjs';
import { exerciseOnboarding } from './onboarding-smoke.mjs';
import { exerciseProjectGovernance, exerciseProjectSettings } from './governance-smoke.mjs';
import { exerciseFinOps } from './finops-smoke.mjs';
import { exerciseHttpConnections } from './http-connections-smoke.mjs';
import { configureModelCatalog, exerciseModelRevocation } from './model-catalog-smoke.mjs';
import { exerciseEmptyReconciliation } from './reconciliation-smoke.mjs';
import { exerciseRunFilters } from './run-filters-smoke.mjs';
import { heading } from './console-smoke-client.mjs';

const base = new URL(process.env.WION_CONSOLE_TEST_URL);
assert.equal(base.origin, `http://127.0.0.1:${base.port}`);
const adminSecret = process.env.WION_API_PLATFORM_ADMIN_TOKEN;
const editorSecret = process.env.WION_API_EDITOR_TOKEN;
const orgApi = `/v1/organizations/${process.env.WION_ORG_ID}`;
const browser = await chromium.launch({
  ...(process.env.WION_CONSOLE_TEST_BROWSER ? { executablePath: process.env.WION_CONSOLE_TEST_BROWSER } : {}),
});
const failures = [];
let step = 'launch';
try {
  const admin = await browser.newContext({ baseURL: base.origin });
  const page = await admin.newPage();
  watch(page);

  step = 'local sign-in rejects invalid credentials';
  await page.goto('/console/');
  await page.getByLabel('Local access token').fill('invalid-local-token');
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await page.getByRole('alert').getByText(/Sign-in failed/).waitFor();
  assert.equal(await page.getByLabel('Local access token').inputValue(), '');

  step = 'open the seeded Control workspace';
  await signIn(page, '/console/', adminSecret);
  await heading(page, 'Workspaces');
  await page.locator(`a[href="/console${orgApi.slice('/v1'.length)}"]`).waitFor({ timeout: 20_000 });
  assert.equal(await page.getByRole('link', { name: 'Identity', exact: true }).count(), 0);
  assert.equal(await page.evaluate(() => localStorage.length + sessionStorage.length), 0);

  const adminToken = `Bearer ${adminSecret}`;
  const nextStep = value => { step = value; };
  const onboarding = await exerciseOnboarding({
    browser, base, page, adminToken, editorSubject: 'local:editor',
    memberSubject: 'local:reader', signIn: (editorPage, path) => signIn(editorPage, path, editorSecret),
    watch, nextStep, fixture: randomUUID().slice(0, 8),
  });
  await exerciseProjectGovernance({ page, adminToken, subject: 'local:editor', nextStep, ...onboarding });

  const model = await configureModelCatalog({ page, adminToken, nextStep, ...onboarding });
  const admission = await exerciseAuthoring({
    browser, base, admin, adminToken, model, ...onboarding, fixture: randomUUID(),
    signIn: (authorPage, path) => signIn(authorPage, path, editorSecret),
    localAuthor: 'local:editor', failures, nextStep,
  });
  await exerciseModelRevocation({ page, adminToken, model, admission, nextStep, ...onboarding });
  await page.getByRole('link', { name: 'Projects', exact: true }).click();
  await page.getByRole('main').locator(`a[href="/console${onboarding.projectApi.slice(3)}"]`).click();
  await exerciseFinOps({ page, adminToken, admission, nextStep, localOnly: true, ...onboarding });
  await exerciseRunFilters({ page, adminToken, admission, nextStep, ...onboarding });
  await exerciseProjectSettings({ page, adminToken, admission, nextStep, ...onboarding });
  await exerciseHttpConnections({ page, adminToken, nextStep, ...onboarding,
    reload: (target, path) => signIn(target, path, adminSecret) });
  await exerciseDeploymentRevocation({ page, adminToken, model, nextStep, ...onboarding });
  step = 'open empty reconciliation queues from Operations';
  await exerciseEmptyReconciliation(page);
  await exerciseModelPickerPagination({ browser, base, admin, adminToken, ...onboarding, watch, nextStep,
    signIn: (target, path) => signIn(target, path, adminSecret) });

  step = 'sign out of the local console';
  await page.getByRole('link', { name: 'Sign out', exact: true }).click();
  await heading(page, 'Sign out of WionAgent');
  await page.getByRole('button', { name: 'Sign out', exact: true }).click();
  await page.getByLabel('Local access token').waitFor();
  await page.goto('/console/');
  await heading(page, 'Sign in to the console');
  assert.deepEqual(failures, []);
  console.log('Control browser smoke passed: local sign-in, onboarding, catalog, publication, admission, Run filters, FinOps, HTTP connections, revocation, empty reconciliation and sign-out.');
} catch (error) {
  console.error(`Control browser smoke failed during ${step} (${error.name}).`);
  if (error.code === 'ERR_ASSERTION') console.error(error.message);
  const location = error.stack?.match(/(?:approval-revocation|authoring|control|console|finops|governance|http-connections|model-catalog|onboarding|reconciliation|run-filters)-smoke(?:-client)?\.mjs:\d+:\d+/)?.[0];
  if (location) console.error(location);
  process.exitCode = 1;
} finally {
  await browser.close();
}

function watch(page) {
  page.on('pageerror', () => failures.push('Unhandled browser error'));
  page.on('console', message => {
    if (/content security policy/i.test(message.text())) failures.push('Content Security Policy violation');
  });
}

async function signIn(page, path, token) {
  await page.goto(path);
  await page.getByLabel('Local access token').fill(token);
  const accepted = page.waitForResponse(response => new URL(response.url()).pathname === '/v1/access' && response.ok());
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await accepted;
  return `Bearer ${token}`;
}
