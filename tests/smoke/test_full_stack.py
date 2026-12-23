#!/usr/bin/env python3
"""Exercise the root Compose stack with an OpenIddict user and durable probes."""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import time
from uuid import uuid4

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "src/IdentityPlane/tests"))

from oidc_client import ISSUER, browser, get_human, ok, request
from reconciliation_fixture import prepare_reconciliation


def observe(read, accept, description, seconds=45):
    deadline = time.monotonic() + seconds
    while time.monotonic() < deadline:
        value = read()
        if accept(value):
            return value
        time.sleep(0.25)
    raise AssertionError(f"Timed out waiting for {description}")


class FullStack:
    def __init__(self, compose):
        self.compose = compose
        self.client = browser()
        self.token = get_human(self.client)["access_token"]
        self.org = uuid4()
        self.project = uuid4()
        org_path = f"/v1/organizations/{self.org}"
        self.project_path = f"{org_path}/projects/{self.project}"
        self.api("/v1/organizations", {"id": str(self.org), "name": "Full stack E2E", "budgetUsd": 10}, 201)
        self.api(org_path + "/projects", {"id": str(self.project), "name": "Refund workflows", "budgetUsd": 5}, 201)

    def api(self, path, body=None, expected=200, *, method=None):
        status, _, response = request(self.client, ISSUER + path, bearer=self.token,
                                      json_body=body, method=method or ("POST" if body is not None else "GET"))
        assert status == expected, f"{path} returned HTTP {status}, expected {expected}"
        return json.loads(response) if response else None

    def command(self, *args, stdin=None):
        return subprocess.run([*self.compose, *args], input=stdin, capture_output=True,
                              encoding="utf-8", timeout=35, check=False)

    def require(self, *args, stdin=None):
        result = self.command(*args, stdin=stdin)
        assert result.returncode == 0, f"Compose command failed: {' '.join(args[:4])}"
        return result.stdout

    def publish(self, example):
        prefix = self.project_path + "/workflows"
        bundle = self.api(f"{self.project_path}/catalog/examples/{example}")
        bundle["provider"] = "mock"
        preview = self.api(prefix + "/validate", bundle)
        assert preview["compilerVersion"] == "dag-v5"
        deployment = self.api(prefix + "/publish", bundle)["deploymentId"]
        detail = self.api(f"{self.project_path}/deployments/{deployment}")
        assert detail["manifest"]["Plan"]["WorkflowVersionId"] == preview["workflowVersionId"]
        return deployment

    def publish_from_draft(self):
        model = self.api("/v1/platform/model-versions", {
            "provider": "mock", "inputUsdPerToken": 0.000037, "outputUsdPerToken": 0.000041,
            "cachedInputUsdPerToken": 0,
        })
        model_id = model["id"]
        grant = {"enabled": True, "expectedRevision": 0}
        self.api(f"/v1/organizations/{self.org}/model-entitlements/{model_id}",
                 grant, 204, method="PUT")
        self.api(f"{self.project_path}/model-entitlements/{model_id}", grant, 204, method="PUT")
        bundle = self.api(f"{self.project_path}/catalog/examples/refund-dynamic")
        bundle.update(provider="mock", modelVersionId=model_id)
        draft = uuid4()
        self.api(f"{self.project_path}/drafts/workflows", {
            "id": str(draft), "expectedRevision": 0, "definition": bundle,
        }, 201, method="PUT")
        route = f"{self.project_path}/drafts/{draft}"
        preview = self.api(f"{route}/validate", {"expectedRevision": 1})
        deployment = self.api(f"{route}/publish", {"expectedRevision": 1})["deploymentId"]
        detail = self.api(f"{self.project_path}/deployments/{deployment}")["manifest"]
        assert detail["ModelVersionId"] == model_id
        assert detail["PriceVersionId"] == model["price"]["priceVersionId"]
        assert detail["Plan"]["WorkflowVersionId"] == preview["workflowVersionId"]
        assert preview["compilerVersion"] == "dag-v5"
        ok("OIDC authoring binds a registered and granted resource to a published draft")
        return deployment

    def admit(self, deployment, *, budget=0.05, order="ORD-1001"):
        run = uuid4()
        path = f"{self.project_path}/runs"
        payload = {"runId": str(run), "deploymentId": deployment, "budgetUsd": budget, "input": {"orderId": order}}
        accepted = self.api(path, payload, 202)
        assert accepted == {"runId": str(run), "deploymentId": deployment, "statusUrl": f"{path}/{run}"}
        assert self.api(path, payload, 202) == accepted
        return run

    def run_path(self, run):
        return f"{self.project_path}/runs/{run}"

    def workflow_id(self, run):
        return f"wionagent/{self.org.hex}/{self.project.hex}/{run.hex}"

    def state(self, run):
        query = f"""
            BEGIN READ ONLY;
            SELECT json_build_object(
                'status', status, 'temporalRunId', temporal_run_id,
                'inputs', (SELECT count(*) FROM execution.artifacts a
                    WHERE (a.org,a.project,a.run_id)=(r.org,r.project,r.run_id) AND kind='input'),
                'commands', (SELECT json_agg(json_build_object('kind', kind, 'state', state, 'id', command_id)
                        ORDER BY sequence_no)
                    FROM execution.outbox o WHERE (o.org,o.project,o.run_id)=(r.org,r.project,r.run_id)))
            FROM execution.runs r WHERE (org,project,run_id)=('{self.org}','{self.project}','{run}');
            COMMIT;
        """
        output = self.require("exec", "-T", "postgres", "psql", "-XqAt", "-v", "ON_ERROR_STOP=1",
                              "-U", "wion", "-d", os.environ["WION_INFRA_DATABASE"], stdin=query)
        return json.loads(output)

    def temporal(self, action, *args):
        return ("run", "--no-deps", "--rm", "-T", "--entrypoint", "temporal", "temporal-namespace",
                "workflow", action, "--command-timeout", "6s", *args)

    def history(self, run, engine):
        raw = self.require(*self.temporal("show", "--workflow-id", self.workflow_id(run),
                                          "--run-id", engine, "--output", "json"))
        return json.loads(raw)["events"]

    def assert_single_execution(self, run, engine):
        def executions():
            query = f"WorkflowId = '{self.workflow_id(run)}'"
            raw = self.require(*self.temporal("list", "--query", query, "--limit", "2", "--output", "json"))
            return json.loads(raw) or []

        execution, = observe(executions, bool, "Temporal visibility for the completed run")
        assert execution["execution"] == {"workflowId": self.workflow_id(run), "runId": engine}

    def acknowledged(self, run, kind):
        state = observe(lambda: self.state(run),
                        lambda value: any(cmd["kind"] == kind and cmd["state"] == "sent" for cmd in value["commands"]),
                        f"{kind} outbox ACK")
        command, = [cmd for cmd in state["commands"] if cmd["kind"] == kind]
        return state["temporalRunId"], command

    def result(self, run, status):
        result = observe(lambda: self.api(self.run_path(run)),
                         lambda value: value["status"] not in ("accepted", "running", "cancel_requested"),
                         f"{status} run projection")
        assert result["status"] == status, (result["status"], (result.get("result") or {}).get("errorCode"))
        return result

    def pending_approval(self, run):
        gate, = observe(lambda: [gate for gate in self.api(self.run_path(run) + "/approvals")
                                 if gate["state"] == "pending"], bool, "pending approval")
        return gate

    def wait_for_control(self):
        observe(lambda: request(self.client, ISSUER + "/v1/access", bearer=self.token)[0],
                lambda status: status == 200, "Control Plane through console proxy")

    def start_previous_control(self, binary):
        artifact = Path(binary).resolve(strict=True)
        assert artifact.is_file() and artifact.suffix == ".dll"
        override = {"services": {"control-plane-host": {
            "entrypoint": ["dotnet", artifact.name],
            "volumes": [{
                "type": "bind", "source": str(artifact.parent), "target": "/app", "read_only": True,
            }],
        }}}
        with tempfile.TemporaryDirectory(prefix="wion-control-cutover-") as directory:
            path = Path(directory) / "previous.json"
            path.write_text(json.dumps(override), encoding="utf-8")
            self.require("-f", str(path), "up", "-d", "--no-deps", "--force-recreate",
                         "--wait", "--wait-timeout", "25", "control-plane-host")
        self.wait_for_control()


def verify_start_recovery(stack, deployment):
    stack.require("stop", "durable-dispatch-worker")
    try:
        run = stack.admit(deployment)
        snapshot = stack.api(stack.run_path(run))
        assert snapshot["status"] == "accepted" and snapshot["temporalRunId"] is None
        state = stack.state(run)
        assert state["status"] == "accepted" and state["temporalRunId"] is None and state["inputs"] == 1
        command, = state["commands"]
        assert command["kind"] == "start" and command["state"] == "pending"
        missing = stack.command(*stack.temporal("describe", "--workflow-id", stack.workflow_id(run)))
        assert missing.returncode != 0
        assert "not found" in (missing.stdout + missing.stderr).lower()
    finally:
        stack.require("start", "durable-dispatch-worker")

    engine, _ = stack.acknowledged(run, "start")
    result = stack.result(run, "completed")
    assert result["temporalRunId"] == engine and result["result"]["output"]["artifactId"]
    assert result["modelCalls"] == 1 and result["spent"] > 0 and result["reserved"] == 0
    assert stack.api(stack.run_path(run) + "/output")["decision"] == "eligible"
    verify_history(stack, run, engine)
    stack.assert_single_execution(run, engine)
    ok("Committed admission survives dispatcher outage and produces one Temporal execution and accepted artifact")


def verify_history(stack, run, engine):
    history = stack.history(run, engine)
    events = {event.get("eventType") for event in history}
    start = history[0]["workflowExecutionStartedEventAttributes"]
    suffix = f".{stack.org.hex}.{stack.project.hex}"
    assert start["workflowType"]["name"] == "wionagent.dynamic-workflow.v4"
    assert start["originalExecutionRunId"] == engine
    assert start["taskQueue"]["name"] == "wionagent.workflow.v4" + suffix
    assert "EVENT_TYPE_WORKFLOW_EXECUTION_COMPLETED" in events
    scheduled = {attrs["activityType"]["name"]: (attrs["activityId"], attrs["taskQueue"]["name"])
                 for event in history if (attrs := event.get("activityTaskScheduledEventAttributes"))}
    assert scheduled["wionagent.execute-task.v1"] == ("node:lookup", "wionagent.task.v1" + suffix)
    assert scheduled["wionagent.execute-agent.v1"] == ("node:advice", "wionagent.agent.v3" + suffix)


def verify_approval_and_cancel(stack, deployment):
    previous_binary = os.environ.get("WION_TEST_CONTROL_PREVIOUS_BINARY")
    if previous_binary:
        stack.start_previous_control(previous_binary)
    approved = stack.admit(deployment)
    gate = stack.pending_approval(approved)
    engine, start = stack.acknowledged(approved, "start")
    stack.require("stop", "control-plane-host")
    try:
        state = stack.state(approved)
        assert state["temporalRunId"] == engine and state["commands"] == [start]
        history = stack.history(approved, engine)
        assert history[0]["workflowExecutionStartedEventAttributes"]["originalExecutionRunId"] == engine
        stack.require("restart", "task-worker")
    finally:
        recreate = "--force-recreate" if previous_binary else "--no-recreate"
        stack.require("up", "-d", "--no-deps", recreate, "--wait", "--wait-timeout", "25",
                      "control-plane-host")
        stack.wait_for_control()

    assert stack.pending_approval(approved)["nodeId"] == gate["nodeId"]
    command = {"commandId": str(uuid4()), "decision": "approve", "useUpdate": True}
    route = stack.run_path(approved) + f"/approvals/{gate['nodeId']}/decision"
    stack.api(route, command, 204)
    stack.api(route, command, 204)
    assert stack.acknowledged(approved, "approval_update") == (
        engine, {"kind": "approval_update", "state": "sent", "id": command["commandId"]})
    result = stack.result(approved, "completed")
    assert result["temporalRunId"] == engine and result["result"]["outcome"] == "approved"
    assert stack.api(stack.run_path(approved) + "/output")["orderId"] == "ORD-1001"
    history = stack.history(approved, engine)
    started = history[0]["workflowExecutionStartedEventAttributes"]
    assert started["workflowType"]["name"] == "wionagent.dynamic-workflow.v4"
    activities = [event["activityTaskScheduledEventAttributes"]["activityId"] for event in history
                  if "activityTaskScheduledEventAttributes" in event]
    assert activities.count("node:merge") == 1 and "node:fan-out" not in activities
    steps = stack.api(stack.run_path(approved) + "/steps")
    fork, = [step for step in steps if step["nodeId"] == "fan-out"]
    assert fork["state"] == "completed" and fork["attempt"] == 0
    assert any(event.get("workflowExecutionUpdateAcceptedEventAttributes") for event in history)
    stack.assert_single_execution(approved, engine)
    change = "Control binary cutover" if previous_binary else "Control API restart"
    ok(f"A waiting run resumes in the same Temporal execution after {change} and Task Worker restart")

    canceled = stack.admit(deployment)
    stack.pending_approval(canceled)
    engine, _ = stack.acknowledged(canceled, "start")
    command = {"commandId": str(uuid4())}
    route = stack.run_path(canceled) + "/cancel"
    stack.api(route, command, 204)
    stack.api(route, command, 204)
    assert stack.acknowledged(canceled, "cancel") == (
        engine, {"kind": "cancel", "state": "sent", "id": command["commandId"]})
    result = stack.result(canceled, "canceled")
    assert result["temporalRunId"] == engine
    stack.api(stack.run_path(canceled) + "/output", expected=409)
    assert any(event.get("workflowExecutionCancelRequestedEventAttributes")
               for event in stack.history(canceled, engine))
    ok("Approval and cancel commands are acknowledged once and change the expected Temporal execution")


def main():
    assert sys.argv[1:], "Run with tests/run-e2e.sh"
    stack = FullStack(sys.argv[1:])
    services = stack.require("ps", "--status", "running", "--services").splitlines()
    workers = {service for service in services if service.endswith("-worker")}
    assert workers == {"task-worker", "agent-worker", "durable-dispatch-worker"}, workers
    verify_start_recovery(stack, stack.publish_from_draft())
    verify_approval_and_cancel(stack, stack.publish("refund-parallel-approval"))
    if fixture_path := os.environ.get("WION_TEST_RECONCILIATION_FIXTURE"):
        prepare_reconciliation(stack, Path(fixture_path), observe)


if __name__ == "__main__":
    main()
