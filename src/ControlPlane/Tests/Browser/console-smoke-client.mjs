import assert from 'node:assert/strict';

export async function heading(page, name) {
  await page.getByRole('heading', { name, exact: true }).waitFor({ timeout: 20_000 });
}

export async function api(context, token, method, path, status, data) {
  const response = await context.request.fetch(path, { method, headers: { Authorization: token }, data });
  assert.equal(response.status(), status, `${method} ${path} returned an unexpected status`);
  return status === 200 ? response.json() : undefined;
}
