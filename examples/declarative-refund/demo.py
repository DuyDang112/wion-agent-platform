#!/usr/bin/env python3
"""Provision and run the synthetic declarative refund review through the Control Plane API."""
import json
import os
from pathlib import Path
import time
import urllib.error
import urllib.request
import uuid

ROOT = Path(__file__).resolve().parent
BASE = os.getenv("WION_API_URL", "http://127.0.0.1:8090").rstrip("/")
API_TOKEN = os.getenv("WION_API_PLATFORM_ADMIN_TOKEN", "local-api-platform-admin-token-change-me-01")
CONNECTOR_TOKEN = os.environ["WION_DEMO_TASK_TOKEN"]


def request(path, method="GET", body=None, expected=200):
    message = urllib.request.Request(BASE + path, method=method,
        headers={"Authorization": "Bearer " + API_TOKEN, "Content-Type": "application/json"},
        data=json.dumps(body).encode() if body is not None else None)
    try:
        with urllib.request.urlopen(message, timeout=15) as response:
            assert response.status == expected, (path, response.status, expected)
            raw = response.read()
            return json.loads(raw) if raw else None
    except urllib.error.HTTPError as error:
        raise RuntimeError(f"{method} {path} returned HTTP {error.code}") from None


def observe(read, predicate, seconds=60):
    deadline = time.monotonic() + seconds
    while time.monotonic() < deadline:
        value = read()
        if predicate(value):
            return value
        time.sleep(.25)
    raise TimeoutError("Expected durable workflow state was not reached")


def main():
    org, project = str(uuid.uuid4()), str(uuid.uuid4())
    prefix = f"/v1/organizations/{org}/projects/{project}"
    request("/v1/organizations", "POST", {"id": org, "name": "Synthetic refund demo", "budgetUsd": 10}, 201)
    request(f"/v1/organizations/{org}/projects", "POST", {"id": project, "name": "Refund review", "budgetUsd": 5}, 201)

    connection = request(prefix + "/connections/import-yaml", "POST",
        {"connectionYaml": (ROOT / "connection.yaml").read_text()})
    published = request(prefix + "/connections", "POST", connection)
    request(prefix + f"/connections/{published['connectionId']}/credential", "PUT", {
        "connectionVersionId": published["connectionVersionId"],
        "expectedRevision": published["revision"], "secret": CONNECTOR_TOKEN,
    })

    versions = []
    for filename in ("order-lookup.yaml", "refund-eligibility.yaml"):
        task = request(prefix + "/tasks/import-yaml", "POST", {"taskYaml": (ROOT / filename).read_text()})
        task_id = str(uuid.uuid4())
        request(prefix + "/tasks/drafts", "POST", {"id": task_id, "expectedRevision": 0, "definition": task}, 201)
        result = request(prefix + f"/tasks/{task_id}/publish", "POST", {"expectedRevision": 1})
        request(prefix + f"/tasks/versions/{result['versionId']}/permission", "PUT",
            {"expectedRevision": 1, "enabled": True})
        versions.append({"versionId": result["versionId"], "digest": result["digest"]})

    def publish(text):
        bundle = request(prefix + "/workflows/import-yaml", "POST",
            {"workflowYaml": text, "agentYaml": [], "provider": "mock", "taskVersions": versions})
        assert request(prefix + "/workflows/validate", "POST", bundle)["compilerVersion"] == "dag-v3"
        return request(prefix + "/workflows/publish", "POST", bundle)["deploymentId"]

    def run(deployment, order, outcome, decision=None):
        run_id = str(uuid.uuid4())
        path = prefix + f"/runs/{run_id}"
        body = {"runId": run_id, "deploymentId": deployment, "budgetUsd": 0, "input": {"orderId": order}}
        request(prefix + "/runs", "POST", body, 202)
        request(prefix + "/runs", "POST", body, 202)
        if decision:
            gates = observe(lambda: request(path + "/approvals"), lambda gates: any(g["state"] == "pending" for g in gates))
            gate = next(g for g in gates if g["state"] == "pending")
            request(path + f"/approvals/{gate['nodeId']}/decision", "POST",
                {"commandId": str(uuid.uuid4()), "decision": decision, "useUpdate": True}, 204)
        result = observe(lambda: request(path),
            lambda status: status["status"] not in ("accepted", "running", "cancel_requested"))
        assert result["status"] == "completed" and result["result"]["outcome"] == outcome, (order, result["status"])
        assert result["modelCalls"] == result["spent"] == result["reserved"] == 0
        assert request(prefix + f"/finops/runs/{run_id}/ledger") == []
        output = request(path + "/output")
        assert output == {"orderId": order, "decision": "ineligible" if outcome == "ineligible" else "eligible"}
        receipt, = request(path + "/tools")
        assert receipt["state"] == "confirmed" and receipt["capabilityVersion"] == versions[0]["versionId"]
        print(f"{order} → {outcome}. Confirmed HTTP receipt, zero model calls and zero ledger events.")

    workflow = (ROOT / "workflow.yaml").read_text()
    deployment = publish(workflow)
    run(deployment, "ORD-1001", "approved", "approve")
    run(deployment, "ORD-1001", "rejected", "reject")
    run(deployment, "ORD-1002", "ineligible")
    timeout_workflow = workflow.replace("\nversion: 1\n", "\nversion: 2\n", 1)
    timeout_workflow = timeout_workflow.replace("approvalTimeoutSeconds: 120", "approvalTimeoutSeconds: 3")
    run(publish(timeout_workflow), "ORD-1001", "expired")


if __name__ == "__main__":
    main()
