import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { api, heading } from './console-smoke-client.mjs';

export async function exerciseRunFilters({ page, adminToken, projectApi, siblingApi, admission, nextStep }) {
  nextStep('seed older and newer durable run states for project-wide filtering');
  const client = page.context();
  const runs = `${projectApi}/runs`;
  const { deploymentId, runId } = admission;
  await api(client, adminToken, 'POST', `${runs}/${runId}/cancel`, 204, { commandId: randomUUID() });
  for (let index = 0; index < 13; index++) {
    await api(client, adminToken, 'POST', runs, 202, { ...admission, runId: randomUUID() });
  }

  await switchProject(page, projectApi);
  await openRuns(page);
  const row = page.getByRole('region', { name: 'Run list' }).locator(`a[href="/console${runs.slice(3)}/${runId}"]`);
  await page.getByRole('button', { name: 'Next page' }).waitFor();
  assert.equal(await row.count(), 0);

  nextStep('apply the filters by keyboard at 360px and find an older run');
  const viewport = page.viewportSize();
  await page.setViewportSize({ width: 360, height: 800 });
  try {
    await exerciseMobileFilters(page, runs, deploymentId, row);
  } finally {
    await page.setViewportSize(viewport);
  }

  nextStep('retry a filtered read and discard its state when switching projects');
  const endpoint = url => url.pathname === runs && url.searchParams.get('status') === 'failed';
  await page.route(endpoint, route => route.fulfill({ status: 503 }), { times: 1 });
  await page.getByLabel('Status', { exact: true }).selectOption('failed');
  await page.getByRole('button', { name: 'Apply filters' }).press('Enter');
  await heading(page, 'Could not load this view');
  const retry = watchPage(page, runs, 'failed', deploymentId, '0');
  await page.getByRole('button', { name: 'Refresh view' }).click();
  assert.equal((await retry).status(), 200);
  await page.getByText('No runs match these filters on this page.').waitFor();

  await switchProject(page, siblingApi);
  const sibling = watchPage(page, `${siblingApi}/runs`, null, null, '0');
  await openRuns(page);
  assert.equal((await sibling).status(), 200);
  await page.getByText('No runs on this page.', { exact: true }).waitFor();
  assert.equal(await page.getByLabel('Status', { exact: true }).inputValue(), '');
  assert.equal(await page.getByLabel('Deployment ID', { exact: true }).inputValue(), '');
  await switchProject(page, projectApi);
}

async function exerciseMobileFilters(page, runs, deploymentId, olderRun) {
  const deployment = page.getByLabel('Deployment ID', { exact: true });
  const status = page.getByLabel('Status', { exact: true });
  const apply = page.getByRole('button', { name: 'Apply filters' });
  const clear = page.getByRole('button', { name: 'Clear filters' });
  await status.focus();
  await page.keyboard.press('a');
  assert.equal(await status.inputValue(), 'accepted');
  await page.keyboard.press('Tab');
  assert.equal(await deployment.evaluate(field => field === document.activeElement), true);
  await page.keyboard.insertText(deploymentId);
  await page.keyboard.press('Tab');
  assert.equal(await apply.evaluate(button => button === document.activeElement), true);

  const filtered = watchPage(page, runs, 'accepted', deploymentId, '0');
  await page.keyboard.press('Enter');
  assert.equal((await filtered).status(), 200);
  const next = page.getByRole('button', { name: 'Next page' });
  await next.waitFor();
  const second = watchPage(page, runs, 'accepted', deploymentId, '12');
  await next.press('Enter');
  assert.equal((await second).status(), 200);
  await page.getByText('Page 2', { exact: true }).waitFor();
  const results = page.getByRole('heading', { name: 'Run results', exact: true });
  assert.equal(await results.evaluate(element => element === document.activeElement), true);

  const cleared = watchPage(page, runs, null, null, '0');
  await clear.press('Enter');
  assert.equal((await cleared).status(), 200);
  assert.equal(await deployment.inputValue(), '');
  assert.equal(await status.inputValue(), '');

  await status.selectOption('cancel_requested');
  await deployment.fill(deploymentId);
  const older = watchPage(page, runs, 'cancel_requested', deploymentId, '0');
  await apply.press('Enter');
  assert.equal((await older).status(), 200);
  await olderRun.waitFor();
  const widths = await page.evaluate(() => ({
    viewport: document.documentElement.clientWidth,
    scroll: document.documentElement.scrollWidth,
  }));
  assert.deepEqual(widths, { viewport: 360, scroll: 360 });
}

function watchPage(page, path, status, deploymentId, offset) {
  return page.waitForResponse(response => {
    const { pathname, searchParams } = new URL(response.url());
    return pathname === path && response.request().method() === 'GET' &&
      searchParams.get('status') === status && searchParams.get('deploymentId') === deploymentId &&
      searchParams.get('offset') === offset && searchParams.get('limit') === '13';
  });
}

async function openRuns(page) {
  await page.getByRole('navigation', { name: 'Console navigation' }).getByRole('link', { name: 'Runs', exact: true }).click();
  await heading(page, 'Runs');
}

async function switchProject(page, path) {
  await page.getByRole('link', { name: 'Projects', exact: true }).click();
  await page.getByRole('main').locator(`a[href="/console${path.slice(3)}"]`).click();
}
