import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { api, heading } from './console-smoke-client.mjs';

const orderId = 'ORD-1001';
const schema = properties => JSON.stringify({
  type: 'object', properties, required: Object.keys(properties), additionalProperties: false,
});
const text = { type: 'string' };
const input = schema({ orderId: text });
const output = schema({ orderId: text, status: text, refundable: { type: 'boolean' } });

export async function exerciseTasks({ page, adminToken, projectApi, model, nextStep, signInReader }) {
  const suffix = randomUUID().slice(0, 8);
  const client = page.context();
  const pure = await publishTransform(page, adminToken, projectApi, suffix, nextStep);
  const http = await publishHttpTask(page, adminToken, projectApi, suffix, nextStep);
  const draftPath = `${projectApi}/tasks/${http.taskId}`;
  if (signInReader) {
    nextStep('read the published task and exact dependencies through an OIDC reader deep link');
    const reader = await signInReader(draftPath);
    try {
      await heading(reader.page, http.reference.split('@')[0]);
      const definition = JSON.parse(await reader.page.getByLabel('Task definition (JSON)').inputValue());
      assert.equal(definition.spec.connectionRef, http.connectionRef);
      assert.equal(definition.spec.operationRef, http.operationRef);
      await versionRow(reader.page, http.reference).waitFor();
      for (const action of ['Save task draft', 'Publish task revision 1', 'Grant permission', 'Revoke permission']) {
        assert.equal(await reader.page.getByRole('button', { name: action, exact: true }).count(), 0);
      }
      await api(reader.page.context(), reader.token, 'PUT', `${projectApi}/tasks/versions/${http.versionId}/permission`,
        403, { expectedRevision: 1, enabled: true });
    } finally {
      await reader.page.context().close();
      await reader.setRole(null);
    }
  }

  nextStep('handle stale task grant revision and apply permission against refreshed metadata');
  const path = `${projectApi}/tasks/versions/${http.versionId}/permission`;
  let row = versionRow(page, http.reference);
  await row.getByRole('button', { name: 'Grant permission' }).click();
  await api(client, adminToken, 'PUT', path, 200, { expectedRevision: 1, enabled: false });
  await command(page, 'Confirm grant permission', 'PUT', path, 409);
  await page.getByText('The permission revision changed. Review the refreshed version.', { exact: true }).waitFor();
  await row.getByText('Disabled · Revision 2', { exact: true }).waitFor();
  await changePermission(page, row, path, true);
  await row.getByText('Enabled · Revision 3', { exact: true }).waitFor();

  nextStep('pin the exact declarative task in order-http-lookup and publish the saved workflow revision');
  const deployment = await publishLookup(page, model, projectApi, http);
  const detail = await api(client, adminToken, 'GET', `${projectApi}/deployments/${deployment}`, 200);
  const plan = detail.manifest.Plan;
  assert.equal(plan.Name, 'order-http-lookup');
  assert.equal(plan.Nodes.find(node => node.Id === 'lookup').CapabilityVersionId, http.versionId);
  assert.equal(plan.CompilerVersion, 'dag-v5');
  await api(client, adminToken, 'GET', `${projectApi}/tasks/${pure.taskId}/versions`, 200);

  nextStep('run the declarative HTTP lookup and check its durable receipt and accepted connector output');
  await page.getByRole('link', { name: 'Deployment', exact: true }).click();
  const run = await startLookup(page, projectApi);
  await heading(page, 'Run details');
  const completed = await terminal(client, adminToken, run);
  assert.equal(completed.status, 'completed');
  assert.equal(completed.result.outcome, 'found');
  assert.equal(completed.modelCalls, 0);
  await page.getByRole('button', { name: 'Load accepted output' }).click({ timeout: 25_000 });
  const expected = { orderId, status: 'delivered', refundable: true };
  assert.deepEqual(JSON.parse(await page.getByTestId('accepted-output').textContent()), expected);
  const tools = await api(client, adminToken, 'GET', run + '/tools', 200);
  assert.equal(tools.length, 1);
  assert.equal(tools[0].nodeId, 'lookup');
  assert.equal(tools[0].capabilityVersion, http.versionId);
  assert.equal(tools[0].handler, 'task.http.v1');
  assert.equal(tools[0].state, 'confirmed');
  const steps = await api(client, adminToken, 'GET', run + '/steps', 200);
  assert.equal(steps.find(step => step.nodeId === 'lookup').capabilityVersionId, http.versionId);

  nextStep('revoke the task after a second run is admitted and before its HTTP node dispatches');
  const waiting = await admitGatedLookup(client, adminToken, projectApi, model, http);
  await openTask(page, http.reference.split('@')[0]);
  row = versionRow(page, http.reference);
  await changePermission(page, row, path, false);
  await row.getByText('Disabled · Revision 4', { exact: true }).waitFor();
  await api(client, adminToken, 'POST', `${waiting}/approvals/before-lookup/decision`, 204,
    { commandId: randomUUID(), decision: 'approve' });
  const denied = await terminal(client, adminToken, waiting);
  assert.equal(denied.status, 'failed');
  assert.equal(denied.result.errorCode, 'tool_dispatch_denied');
  assert.equal(denied.result.output, null);
  const deniedSteps = await api(client, adminToken, 'GET', waiting + '/steps', 200);
  const deniedLookup = deniedSteps.find(step => step.nodeId === 'lookup');
  assert.equal(deniedLookup.capabilityVersionId, http.versionId);
  assert.equal(deniedLookup.state, 'failed');
  assert.deepEqual(await api(client, adminToken, 'GET', waiting + '/tools', 200), []);
  await api(client, adminToken, 'GET', waiting + '/output', 409);

  nextStep('verify new admission is denied and the first receipt and accepted output remain available');
  const fresh = runRequest(deployment);
  const response = await client.request.post(projectApi + '/runs', {
    headers: { Authorization: adminToken }, data: fresh,
  });
  assert.equal(response.status(), 403);
  assert.equal((await response.json()).code, 'task_permission_denied');
  await api(client, adminToken, 'GET', `${projectApi}/runs/${fresh.runId}`, 404);
  assert.deepEqual(await api(client, adminToken, 'GET', run + '/tools', 200), tools);
  assert.deepEqual(await api(client, adminToken, 'GET', run + '/output', 200), expected);
}

async function publishTransform(page, token, projectApi, suffix, nextStep) {
  nextStep('import a pure transform, compare a stale draft and publish the resolved revision');
  const name = `orders.console-transform-${suffix}`;
  await newTask(page);
  await page.getByText('Import task YAML', { exact: true }).click();
  const yaml = `apiVersion: wionagent.io/task/v1
name: ${name}
version: 1
kind: transform
inputSchema: '${input}'
outputSchema: '${schema({ orderId: text, label: text })}'
spec:
  copyFields:
    orderId: orderId
  literals:
    label: imported
`;
  await page.getByLabel('Task YAML', { exact: true }).fill(yaml);
  await command(page, 'Import task definition', 'POST', projectApi + '/tasks/import-yaml', 200);
  await page.getByText('Task YAML loaded into the definition editor.', { exact: true }).waitFor();
  const definition = JSON.parse(await taskJson(page).inputValue());
  const id = await saveTask(page, projectApi, name);
  await openTask(page, name);
  const original = JSON.parse(await taskJson(page).inputValue());
  assert.deepEqual(original, definition);

  const local = { ...definition, spec: { ...definition.spec, literals: { label: 'local' } } };
  const server = { ...definition, spec: { ...definition.spec, literals: { label: 'server' } } };
  await taskJson(page).fill(JSON.stringify(local));
  await api(page.context(), token, 'POST', projectApi + '/tasks/drafts', 200,
    { id, expectedRevision: 1, definition: server });
  await command(page, 'Save task draft', 'POST', projectApi + '/tasks/drafts', 409);
  await page.getByRole('button', { name: 'Compare task revision' }).click();
  await page.getByText('Server revision 2', { exact: true }).waitFor();
  await page.getByRole('button', { name: 'Keep my task edits' }).click();
  assert.deepEqual(JSON.parse(await taskJson(page).inputValue()), local);
  await command(page, 'Save task draft', 'POST', projectApi + '/tasks/drafts', 200);
  await page.getByText('Saved task revision 3.', { exact: true }).waitFor();
  const publication = await publishTask(page, projectApi, id, 3);
  assert.equal(publication.reference, name + '@1');
  assert.equal((await api(page.context(), token, 'GET', `${projectApi}/drafts/${id}`, 200)).draft.publishedRevision, 3);
  return { ...publication, taskId: id };
}

async function publishHttpTask(page, token, projectApi, suffix, nextStep) {
  nextStep('choose historical connection and operation versions in the HTTP task editor');
  const context = page.context();
  const connection = {
    apiVersion: 'wionagent.io/connection/v1', name: `orders-console-${suffix}`, version: 1, kind: 'http',
    origin: 'http://connector-demo:8080', authentication: { type: 'none' }, operations: [],
  };
  const path = projectApi + '/connections';
  const old = await api(context, token, 'POST', path, 200, connection);
  await api(context, token, 'POST', path, 200, { ...connection, version: 2 });
  const operation = {
    name: 'orders.lookup', version: 1, method: 'POST', pathTemplate: '/lookup',
    inputSchema: input, bodySchema: input, outputSchema: output, readOnly: true, timeoutSeconds: 5,
  };
  const publish = `${path}/${old.connectionId}/operations/publish`;
  const body = { connectionVersionId: old.connectionVersionId, operation };
  const pin = await api(context, token, 'POST', publish, 200, body);
  await api(context, token, 'POST', publish, 200, {
    ...body, operation: { ...operation, version: 2, pathTemplate: '/unused-lookup' },
  });

  await newTask(page);
  const name = `orders.console-http-${suffix}`;
  await taskJson(page).fill(JSON.stringify({
    apiVersion: 'wionagent.io/task/v1', name, version: 1, kind: 'transform',
    inputSchema: input, outputSchema: output, spec: { bodyFields: { orderId: 'orderId' } },
  }));
  await combo(page, 'Task kind').selectOption('http');
  await combo(page, 'HTTP connection').selectOption(old.connectionId);
  await combo(page, 'Task connection version').selectOption(old.connectionVersionId);
  await combo(page, 'Task operation version').selectOption(pin.versionId);
  await page.getByRole('button', { name: 'Use selected HTTP versions' }).click();
  const connectionRef = `${connection.name}@1`;
  const operationRef = `${operation.name}@1`;
  const savedSpec = await eventually(async () => {
    const spec = JSON.parse(await taskJson(page).inputValue()).spec;
    return spec.connectionRef && spec.operationRef ? spec : null;
  });
  assert.deepEqual(savedSpec, { bodyFields: { orderId: 'orderId' }, connectionRef, operationRef });
  const id = await saveTask(page, projectApi, name);
  const publication = await publishTask(page, projectApi, id, 1);
  await versionRow(page, publication.reference).getByText('Disabled · Revision 1', { exact: true }).waitFor();
  return { ...publication, taskId: id, connectionRef, operationRef };
}

async function publishLookup(page, model, projectApi, task) {
  await page.getByRole('link', { name: 'Workflows', exact: true }).click();
  await page.getByRole('link', { name: 'New workflow' }).click();
  await combo(page, 'Catalog example').selectOption('order-http-lookup');
  await command(page, 'Load example', 'GET', projectApi + '/catalog/examples/order-http-lookup', 200);
  await page.getByText('Definition loaded. Save it to create a draft revision.', { exact: true }).waitFor();
  const editor = page.getByLabel('Workflow JSON');
  const workflow = JSON.parse(await editor.inputValue());
  workflow.nodes.find(node => node.id === 'lookup').uses = task.reference;
  await editor.fill(JSON.stringify(workflow));
  await combo(page, 'Provider').selectOption('mock');
  await page.getByLabel('Model version ID').fill(model.id);
  await page.getByRole('button', { name: 'Choose task version' }).click();
  await combo(page, 'Available task version').selectOption(task.versionId);
  await page.getByRole('button', { name: 'Pin selected task version' }).click();
  const save = await command(page, 'Save draft', 'PUT', projectApi + '/drafts/workflows', 201);
  assert.deepEqual(save.request().postDataJSON().definition.taskVersions,
    [{ versionId: task.versionId, digest: task.digest }]);
  const { id } = await save.json();
  await heading(page, 'order-http-lookup');
  await page.getByText(task.versionId, { exact: true }).waitFor();
  const cost = page.getByLabel('Maximum cost (USD)', { exact: true });
  await cost.fill('0.95');
  await cost.press('Tab');
  const revised = await command(page, 'Save draft', 'PUT', projectApi + '/drafts/workflows', 200);
  const revisedBundle = revised.request().postDataJSON().definition;
  assert.deepEqual(revisedBundle.taskVersions, [{ versionId: task.versionId, digest: task.digest }]);
  assert.equal(revisedBundle.modelVersionId, model.id);
  assert.deepEqual(revisedBundle.workflow, { ...save.request().postDataJSON().definition.workflow, maxCostUsd: 0.95 });
  await command(page, 'Validate revision 2', 'POST', `${projectApi}/drafts/${id}/validate`, 200);
  await page.getByRole('button', { name: 'Publish revision 2' }).click();
  return (await (await command(page, 'Confirm publication', 'POST', `${projectApi}/drafts/${id}/publish`, 200)).json()).deploymentId;
}

async function admitGatedLookup(context, token, projectApi, model, task) {
  const bundle = await api(context, token, 'GET', projectApi + '/catalog/examples/order-http-lookup', 200);
  const workflow = bundle.workflow;
  workflow.version += 1;
  const lookup = workflow.nodes.find(node => node.id === 'lookup');
  lookup.uses = task.reference;
  lookup.inputFrom = 'prepare-order';
  workflow.entrypoint = 'prepare-order';
  workflow.nodes.unshift(
    {
      id: 'prepare-order', type: 'map', inputFrom: 'input', next: 'before-lookup', outputSchema: input,
      mappings: [{ target: 'orderId', source: 'input', field: 'orderId' }],
    },
    {
      id: 'before-lookup', type: 'approval', inputFrom: 'prepare-order', approvalTimeoutSeconds: 120,
      cases: [{ value: 'approve', target: 'lookup' }, { value: 'reject', target: 'stopped' }],
      default: 'stopped',
    },
  );
  workflow.nodes.push({ id: 'stopped', type: 'end', inputFrom: 'prepare-order', outcome: 'stopped' });
  const published = await api(context, token, 'POST', projectApi + '/workflows/publish', 200, {
    ...bundle, provider: 'mock', modelVersionId: model.id,
    taskVersions: [{ versionId: task.versionId, digest: task.digest }],
  });
  const request = runRequest(published.deploymentId);
  await api(context, token, 'POST', projectApi + '/runs', 202, request);
  const run = `${projectApi}/runs/${request.runId}`;
  await eventually(async () => (await api(context, token, 'GET', run + '/approvals', 200))
    .some(gate => gate.nodeId === 'before-lookup' && gate.state === 'pending'));
  return run;
}

async function saveTask(page, projectApi, name) {
  const reply = await command(page, 'Save task draft', 'POST', projectApi + '/tasks/drafts', 201);
  await heading(page, name);
  return (await reply.json()).id;
}

async function publishTask(page, projectApi, id, revision) {
  const validated = await command(page, 'Validate task definition', 'POST', projectApi + '/tasks/validate', 200);
  await heading(page, 'Validation passed');
  await page.getByRole('button', { name: `Publish task revision ${revision}` }).click();
  const published = await command(page, 'Confirm task publication', 'POST', `${projectApi}/tasks/${id}/publish`, 200);
  const result = await published.json();
  assert.deepEqual(result, await validated.json());
  await page.getByText(`Published task revision ${revision}.`, { exact: true }).waitFor();
  return result;
}

async function newTask(page) {
  await page.getByRole('link', { name: 'Tasks', exact: true }).click();
  await page.getByRole('link', { name: 'New task', exact: true }).click();
  await heading(page, 'New task');
}

async function openTask(page, name) {
  await page.getByRole('link', { name: 'Tasks', exact: true }).click();
  await page.getByRole('region', { name: 'Task drafts' }).getByRole('link', { name, exact: true }).click();
  await heading(page, name);
}

async function changePermission(page, row, path, enabled) {
  const action = enabled ? 'grant' : 'revoke';
  await row.getByRole('button', { name: enabled ? 'Grant permission' : 'Revoke permission' }).click();
  await command(page, `Confirm ${action} permission`, 'PUT', path, 200);
}

async function startLookup(page, projectApi) {
  await page.getByLabel(/orderId/).fill(orderId);
  await page.getByLabel('Budget (USD)').fill('0');
  const reply = await command(page, 'Start run', 'POST', projectApi + '/runs', 202);
  return `${projectApi}/runs/${(await reply.json()).runId}`;
}

function runRequest(deploymentId) {
  return { runId: randomUUID(), deploymentId, budgetUsd: 0, input: { orderId } };
}

function versionRow(page, reference) {
  return page.getByRole('region', { name: 'Published task versions' }).getByRole('row')
    .filter({ has: page.getByRole('rowheader', { name: new RegExp(`^${reference}`) }) });
}

function combo(page, name) { return page.getByRole('combobox', { name, exact: true }); }
function taskJson(page) { return page.getByLabel('Task definition (JSON)'); }

async function command(page, button, method, path, status) {
  const response = page.waitForResponse(reply => new URL(reply.url()).pathname === path && reply.request().method() === method);
  await page.getByRole('button', { name: button, exact: true }).click();
  const reply = await response;
  assert.equal(reply.status(), status, `${method} ${path} returned an unexpected status`);
  return reply;
}

async function terminal(context, token, run) {
  return eventually(async () => {
    const snapshot = await api(context, token, 'GET', run, 200);
    return snapshot.result ? snapshot : null;
  });
}

async function eventually(read) {
  const deadline = Date.now() + 40_000;
  while (Date.now() < deadline) {
    const value = await read();
    if (value) return value;
    await new Promise(resolve => setTimeout(resolve, 250));
  }
  assert.fail('The expected durable task state did not appear');
}
