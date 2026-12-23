#!/usr/bin/env python3
"""Populate a new, synthetic workspace through the local Console gateway."""

from datetime import datetime, timezone
import json
import os
from pathlib import Path
import sys
import time
from urllib.error import URLError
from uuid import uuid4


ROOT = Path(__file__).resolve().parents[2]
REFUND = ROOT / "examples" / "declarative-refund"
ERP_ENDPOINT = "http://erp-demo:8080/mcp"
ERP_TOKEN_ENDPOINT = "http://identity-api:8080/connect/token"


def local_client():
    port = int(os.getenv("WION_CONTROL_CONSOLE_PORT", "8094"))
    if not 1 <= port <= 65535:
        raise ValueError("WION_CONTROL_CONSOLE_PORT must be a TCP port.")
    origin = f"http://127.0.0.1:{port}"
    os.environ["WION_TEST_IDENTITY_ISSUER"] = origin
    os.environ["WION_TEST_IDENTITY_REDIRECT"] = origin + "/console/callback"
    os.environ.setdefault("WION_IDENTITY_SEED_PASSWORD", "WionAgent-Local-Demo1!")
    sys.path.insert(0, str(ROOT / "src" / "IdentityPlane" / "tests"))
    from oidc_client import browser, get_human, request

    opener = browser()
    bearer = get_human(opener)["access_token"]

    def api(path, method="GET", body=None, expected=200):
        status, _, raw = request(opener, origin + path, bearer=bearer, method=method, json_body=body)
        if status != expected:
            raise RuntimeError(f"{method} {path} returned HTTP {status}, expected {expected}.")
        return json.loads(raw) if raw else None

    return origin, api


class DemoProject:
    def __init__(self, api):
        self.api = api
        self.org = str(uuid4())
        self.id = str(uuid4())
        org_path = f"/v1/organizations/{self.org}"
        suffix = self.org[:8]
        api("/v1/organizations", "POST", {
            "id": self.org, "name": f"Wion Discovery · {suffix}", "budgetUsd": 100,
        }, 201)
        for project_id, name in [(self.id, "Order operations"), (str(uuid4()), "Sandbox")]:
            api(f"{org_path}/projects", "POST", {
                "id": project_id, "name": name, "budgetUsd": 25,
            }, 201)
        self.path = f"{org_path}/projects/{self.id}"

    def request(self, path, method="GET", body=None, expected=200):
        return self.api(self.path + path, method, body, expected)

    def example(self, name):
        return {**self.request(f"/catalog/examples/{name}"), "provider": "mock"}

    def publish(self, bundle, *, from_draft=False):
        if from_draft:
            pins = []
            for agent in bundle["agents"]:
                agent_id = str(uuid4())
                self.request("/drafts/agents", "PUT", {
                    "id": agent_id, "expectedRevision": 0, "definition": agent,
                }, 201)
                pins.append({"id": agent_id, "revision": 1})
            definition = {**bundle, "agents": [], "agentDrafts": pins}
            draft_id = str(uuid4())
            self.request("/drafts/workflows", "PUT", {
                "id": draft_id, "expectedRevision": 0, "definition": definition,
            }, 201)
            path = f"/drafts/{draft_id}"
            request = {"expectedRevision": 1}
        else:
            path = "/workflows"
            request = bundle
        self.request(f"{path}/validate", "POST", request)
        return self.request(f"{path}/publish", "POST", request)["deploymentId"]

    def admit(self, deployment, *, budget=0.05, order="ORD-1001", conversation=None):
        run_id = str(uuid4())
        admission = {
            "runId": run_id, "deploymentId": deployment, "budgetUsd": budget,
            "input": {"orderId": order},
        }
        if conversation:
            admission["conversationId"] = conversation
        self.request("/runs", "POST", admission, 202)
        return f"/runs/{run_id}"


def seed_governance(project):
    month = datetime.now(timezone.utc).strftime("%Y-%m-01")
    subject = project.api("/v1/access")["subject"]
    project.request("/members", "PUT", {"subject": subject, "role": "admin"}, 204)
    role = str(uuid4())
    project.request(f"/governance/roles/{role}", "PUT", {
        "name": "Demo audit reader", "permissions": ["read"], "expectedRevision": 0,
    })
    project.request("/governance/service-accounts", "POST", {
        "id": str(uuid4()), "name": "Demo reporting", "roleId": role, "lifetimeDays": 7,
    })
    project.api(f"/v1/organizations/{project.org}/budget/monthly", "PUT", {
        "month": month, "limitUsd": 35, "expectedRevision": 0,
    }, 204)
    project.request("/finops/monthly", "PUT", {
        "month": month, "limitUsd": 10, "expectedRevision": 0,
    }, 204)


def seed_http_tasks(project):
    definition = project.request("/connections/import-yaml", "POST", {
        "connectionYaml": (REFUND / "connection.yaml").read_text(encoding="utf-8"),
    })
    connection = project.request("/connections", "POST", definition)
    project.request(f"/connections/{connection['connectionId']}/credential", "PUT", {
        "connectionVersionId": connection["connectionVersionId"],
        "expectedRevision": connection["revision"],
        "secret": os.getenv("WION_DEMO_TASK_TOKEN", "local-synthetic-connector-token-change-me"),
    })
    pins = []
    for filename in ("order-lookup.yaml", "refund-eligibility.yaml"):
        task = project.request("/tasks/import-yaml", "POST", {
            "taskYaml": (REFUND / filename).read_text(encoding="utf-8"),
        })
        draft_id = str(uuid4())
        project.request("/tasks/drafts", "POST", {
            "id": draft_id, "expectedRevision": 0, "definition": task,
        }, 201)
        version = project.request(f"/tasks/{draft_id}/publish", "POST", {"expectedRevision": 1})
        project.request(f"/tasks/versions/{version['versionId']}/permission", "PUT", {
            "expectedRevision": 1, "enabled": True,
        })
        pins.append({"versionId": version["versionId"], "digest": version["digest"]})
    bundle = project.request("/workflows/import-yaml", "POST", {
        "workflowYaml": (REFUND / "review-workflow.yaml").read_text(encoding="utf-8"),
        "agentYaml": [(REFUND / "review-agent.yaml").read_text(encoding="utf-8")],
        "provider": "mock", "taskVersions": pins,
    })
    return project.publish(bundle, from_draft=True)


def seed_mcp(project):
    server, connection, tool = (str(uuid4()) for _ in range(3))
    client_id = "discovery-erp-" + project.id
    client = project.api("/v1/identity/clients", "POST", {
        "clientId": client_id, "organizationId": project.org, "projectId": project.id,
        "scope": "mcp_erp_read", "audience": "wionagent-erp",
    })
    project.request("/mcp/servers", "POST", {
        "id": server, "name": "Synthetic ERP", "kind": "internal",
        "endpoint": ERP_ENDPOINT, "tokenEndpoint": ERP_TOKEN_ENDPOINT,
        "audience": "wionagent-erp", "scopes": "mcp_erp_read",
    }, 204)
    path = f"/mcp/connections/{connection}"
    project.request(path, "PUT", {
        "serverId": server, "authMode": "client_credentials", "clientId": client_id,
        "secret": client["secret"], "enabled": True, "expectedRevision": 0,
    }, 204)
    discovery = project.request(f"{path}/discover", "POST")
    schema = next((row for row in discovery["tools"] if row["name"] == "lookup_order"), None)
    if schema is None:
        raise RuntimeError("The local ERP did not advertise lookup_order.")
    project.request(f"{path}/sync-tool", "POST", {
        "id": tool, "name": "demo-erp-lookup", "version": 1, "remoteName": "lookup_order",
        "expectedConnectionRevision": discovery["connectionRevision"], "confirmReadOnly": True,
        "expectedInputSchema": schema["inputSchema"], "expectedOutputSchema": schema["outputSchema"],
    }, 204)
    project.request(f"/mcp/tools/{tool}/permission", "PUT", {
        "enabled": True, "expectedRevision": 0,
    }, 204)
    return project.publish({
        "provider": "mock",
        "workflow": {
            "name": "demo-erp-read", "version": 1, "entrypoint": "lookup",
            "inputSchema": schema["inputSchema"], "maxModelCalls": 0, "maxCostUsd": 0,
            "nodes": [
                {"id": "lookup", "type": "task", "uses": "demo-erp-lookup@1", "next": "done"},
                {"id": "done", "type": "end", "inputFrom": "lookup", "outcome": "completed"},
            ],
        },
    })


def wait_for(read, accept, label):
    deadline = time.monotonic() + 90
    while time.monotonic() < deadline:
        value = read()
        if accept(value):
            return value
        time.sleep(0.5)
    raise TimeoutError(f"Timed out waiting for {label}.")


def pending_gate(project, run):
    gates = wait_for(lambda: project.request(run + "/approvals"),
                     lambda rows: any(row["state"] == "pending" for row in rows), run + " approval")
    return next(row for row in gates if row["state"] == "pending")


def verify_completed(project, run, outcome=None):
    terminal = wait_for(lambda: project.request(run),
                        lambda row: row["status"] not in ("accepted", "running", "cancel_requested"), run)
    if terminal["status"] != "completed" or (outcome and terminal["result"]["outcome"] != outcome):
        raise RuntimeError(f"{run} reached {terminal['status']} instead of the expected completion.")
    project.request(run + "/output")


def seed_runs(project, refund, mcp):
    review = project.example("refund-parallel-approval")
    for node in review["workflow"]["nodes"]:
        if node["type"] == "approval":
            node["approvalTimeoutSeconds"] = 3600
    approval = project.publish(review, from_draft=True)
    knowledge = project.publish(project.example("order-agent-collaboration"), from_draft=True)
    if not project.request(f"/deployments/{knowledge}/knowledge"):
        raise RuntimeError("The grounded example did not publish knowledge access metadata.")
    conversation = str(uuid4())
    memory = project.publish(project.example("order-agent-conversation"), from_draft=True)
    project.request("/conversations", "POST", {
        "conversationId": conversation, "deploymentId": memory, "consentAttested": True,
    }, 204)

    refund_run = project.admit(refund)
    mcp_run = project.admit(mcp, budget=0)
    memory_run = project.admit(memory, conversation=conversation)
    verify_completed(project, refund_run, "reviewed")
    verify_completed(project, mcp_run)
    verify_completed(project, memory_run, "reviewed")
    approved = project.admit(approval)
    gate = pending_gate(project, approved)
    project.request(f"{approved}/approvals/{gate['nodeId']}/decision", "POST", {
        "commandId": str(uuid4()), "decision": "approve",
    }, 204)
    verify_completed(project, approved, "approved")
    pending = project.admit(approval)
    gate = pending_gate(project, pending)

    return [
        ("Completed refund advice", refund_run),
        ("Completed ERP MCP lookup", mcp_run),
        ("Approved run", approved),
        (f"Pending approval until {gate['deadline']}", pending),
        ("Knowledge Access", f"/deployments/{knowledge}"),
        (f"Conversation Consent, ID {conversation}", f"/deployments/{memory}"),
    ]


def main():
    origin, api = local_client()
    project = DemoProject(api)
    console = origin + "/console" + project.path.removeprefix("/v1")
    print(f"Discovery workspace {project.org[:8]} · Order operations: {console}", flush=True)
    seed_governance(project)
    refund = seed_http_tasks(project)
    mcp = seed_mcp(project)
    for label, path in seed_runs(project, refund, mcp):
        print(f"{label}: {console}{path}")


if __name__ == "__main__":
    try:
        main()
    except (AssertionError, KeyError, RuntimeError, TimeoutError, URLError, ValueError) as error:
        sys.exit(f"Console demo seed: {error}")
