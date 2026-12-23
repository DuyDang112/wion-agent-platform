#!/usr/bin/env python3
"""Run the real OpenIddict, Control Plane, Temporal and ERP flow using the Compose ERP stack."""
import json
import os
import sys
import time
import urllib.error
import urllib.request
import uuid

from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "src/IdentityPlane/tests"))

origin = f"http://127.0.0.1:{os.getenv('WION_CONTROL_CONSOLE_PORT', '8094')}"
os.environ.setdefault("WION_TEST_IDENTITY_ISSUER", origin)
os.environ.setdefault("WION_TEST_IDENTITY_REDIRECT",
                      os.environ["WION_TEST_IDENTITY_ISSUER"].rstrip("/") + "/console/callback")
os.environ.setdefault("WION_IDENTITY_SEED_PASSWORD", "WionAgent-Local-Demo1!")

from oidc_client import ISSUER, LoginForm, browser, get_human, jwt_claims, ok, request, token

CONTROL = os.environ.get("WION_TEST_OIDC_CONTROL_BASE_URL", "http://127.0.0.1:8090")
ERP = os.environ.get("WION_TEST_ERP_BASE_URL", "http://127.0.0.1:8093")


def json_request(client, url, expected, bearer=None, body=None, method="GET", label=None):
    headers = {"Accept": "application/json, text/event-stream"}
    if bearer is not None:
        headers["Authorization"] = "Bearer " + bearer
    data = None
    if body is not None:
        headers["Content-Type"] = "application/json"
        data = json.dumps(body).encode()
    req = urllib.request.Request(url, data=data, headers=headers, method=method)
    try:
        response = client.open(req, timeout=20)
    except urllib.error.HTTPError as exc:
        response = exc
    with response:
        assert response.code == expected, f"{label or method}: expected {expected}, got {response.code}"
        raw = response.read(131072)
        media_type = response.headers.get("Content-Type", "").split(";", 1)[0]
        return json.loads(raw) if raw and media_type in ("application/json", "application/problem+json") else None


def initialize(client, access, expected):
    return json_request(client, ERP + "/mcp", expected, access,
                        {"jsonrpc": "2.0", "id": 1, "method": "initialize",
                         "params": {"protocolVersion": "2025-06-18", "capabilities": {},
                                    "clientInfo": {"name": "erp-demo-test", "version": "1"}}}, "POST", "ERP initialize")


def main():
    client = browser()
    for health in [ISSUER + "/.well-known/openid-configuration", CONTROL + "/readyz", ERP + "/healthz"]:
        deadline = time.monotonic() + 45
        while True:
            try:
                if request(client, health)[0] == 200:
                    break
            except (OSError, urllib.error.URLError):
                pass
            if time.monotonic() >= deadline:
                raise RuntimeError(f"Service did not become ready at {health}")
            time.sleep(.5)
    human = get_human(client)
    human_access = human["access_token"]
    org, project, sibling, server, connection, tool, run = [str(uuid.uuid4()) for _ in range(7)]
    route = f"/v1/organizations/{org}/projects/{project}"
    mcp = route + "/mcp"
    client_id = "erp-" + project

    def cp(path, status=200, body=None, method="GET"):
        return json_request(client, CONTROL + path, status, human_access, body, method, path)

    def token_for(secret, scope="mcp_erp_read"):
        return token(client, grant_type="client_credentials", client_id=client_id, client_secret=secret, scope=scope)

    cp("/v1/organizations", 201, {"id": org, "name": "ERP demo", "budgetUsd": 100}, "POST")
    for pid in [project, sibling]:
        cp(f"/v1/organizations/{org}/projects", 201, {"id": pid, "name": "ERP", "budgetUsd": 10}, "POST")
    registration = json_request(client, ISSUER + "/v1/identity/clients", 200, human_access,
                                {"clientId": client_id, "organizationId": org, "projectId": project,
                                 "scope": "mcp_erp_read", "audience": "wionagent-erp"}, "POST", "register OAuth client")
    secret = registration["secret"]
    server_registration = {"id": server, "name": "Internal ERP", "kind": "internal", "endpoint": "http://erp-demo:8080/mcp",
                           "tokenEndpoint": "http://identity-api:8080/connect/token", "audience": "wionagent-erp", "scopes": "mcp_erp_read"}
    connection_registration = {"serverId": server, "authMode": "client_credentials", "clientId": client_id,
                               "secret": secret, "enabled": True, "expectedRevision": 0}
    cp(mcp + "/servers", 204, server_registration, "POST")
    cp(mcp + f"/connections/{connection}", 204, connection_registration, "PUT")
    assert secret not in json.dumps(cp(mcp + "/connections"))
    status, machine = token_for(secret)
    assert status == 200
    initialize(client, None, 401)
    initialize(client, "invalid", 401)
    initialize(client, human_access, 401)
    initialize(client, machine["access_token"], 200)
    assert token_for(secret, "wionagent_api")[0] in (400, 401)
    ok("OpenIddict client credentials, ERP authorization and audience/scope rejection")

    other_mcp = f"/v1/organizations/{org}/projects/{sibling}/mcp"
    cp(other_mcp + f"/connections/{connection}/discover", 422, method="POST")
    cp(other_mcp + "/servers", 204, server_registration, "POST")
    cp(other_mcp + f"/connections/{connection}", 204, connection_registration, "PUT")
    cp(other_mcp + f"/connections/{connection}/discover", 422, method="POST")
    discovery = cp(mcp + f"/connections/{connection}/discover", method="POST")
    schema = next(item for item in discovery["tools"] if item["name"] == "lookup_order")
    sync = {"id": tool, "name": "erp-lookup", "version": 1, "remoteName": "lookup_order",
            "expectedConnectionRevision": discovery["connectionRevision"], "confirmReadOnly": False}
    cp(mcp + f"/connections/{connection}/sync-tool", 422, sync, "POST")
    reviewed = dict(sync, confirmReadOnly=True, expectedInputSchema=schema["inputSchema"],
                    expectedOutputSchema=schema["outputSchema"])
    cp(mcp + f"/connections/{connection}/sync-tool", 409,
       dict(reviewed, expectedConnectionRevision=discovery["connectionRevision"] + 1), "POST")
    stale_schema = dict(reviewed, expectedOutputSchema='{"type":"object","additionalProperties":false}')
    conflict = cp(mcp + f"/connections/{connection}/sync-tool", 409, stale_schema, "POST")
    assert conflict["code"] == "mcp_schema_changed"
    assert not cp(mcp + "/tools")
    cp(mcp + f"/connections/{connection}/sync-tool", 204, reviewed, "POST")
    registered = next(item for item in cp(mcp + "/tools") if item["id"] == tool)
    reference = registered["reference"]
    assert reference == "erp-lookup@1"
    workflow = {"workflow": {"name": "erp-protected-flow", "version": 1, "entrypoint": "lookup",
                            "inputSchema": schema["inputSchema"], "maxModelCalls": 0, "maxCostUsd": 0,
                            "nodes": [{"id": "lookup", "type": "task", "uses": reference, "next": "done"},
                                      {"id": "done", "type": "end", "inputFrom": "lookup", "outcome": "completed"}]},
                "provider": "mock"}
    cp(route + "/workflows/publish", 422, workflow, "POST")
    cp(mcp + f"/tools/{tool}/permission", 204, {"enabled": True, "expectedRevision": 0}, "PUT")
    task = cp(route + "/tasks/validate", body={
        "apiVersion": "wionagent.io/task/v1", "name": "erp-lookup", "version": 1, "kind": "mcp",
        "inputSchema": schema["inputSchema"], "outputSchema": schema["outputSchema"],
        "spec": {"toolRef": reference},
    }, method="POST")
    assert task["reference"] == reference and task["versionId"] == registered["capabilityVersionId"]
    assert cp(route + "/workflows/validate", body=workflow, method="POST")["compilerVersion"] == "dag-v5"
    publication = cp(route + "/workflows/publish", body=workflow, method="POST")
    count_url = ERP + "/demo/lookup-count"
    before = json_request(client, count_url, 200, machine["access_token"])["received"]
    admission = {"runId": run, "deploymentId": publication["deploymentId"], "budgetUsd": 0,
                 "input": {"orderId": "ORD-1001"}}
    cp(route + "/runs", 202, admission, "POST")
    cp(route + "/runs", 202, admission, "POST")
    deadline = time.monotonic() + 90
    while time.monotonic() < deadline:
        snapshot = cp(route + f"/runs/{run}")
        status = snapshot["status"]
        if status not in ("accepted", "running", "cancel_requested"):
            break
        time.sleep(.4)
    assert status == "completed", f"ERP workflow terminal status: {status}"
    assert snapshot["modelCalls"] == snapshot["spent"] == snapshot["reserved"] == 0
    assert cp(route + f"/finops/runs/{run}/ledger") == []
    result = cp(route + f"/runs/{run}/output")
    assert result == {"orderId": "ORD-1001", "status": "confirmed", "organization": org, "project": project}
    receipt, = cp(route + f"/runs/{run}/tools")
    assert receipt["state"] == "confirmed" and receipt["capabilityVersion"] == registered["capabilityVersionId"]
    after = json_request(client, count_url, 200, machine["access_token"])["received"]
    assert after - before == 1
    ok("ERP received one authorized order lookup after duplicate admission")
    cp(mcp + f"/tools/{tool}/permission", 204, {"enabled": False, "expectedRevision": 1}, "PUT")
    cp(route + "/runs", 403, dict(admission, runId=str(uuid.uuid4())), "POST")
    ok("MCP task preserved its capability receipt and live revocation blocked fresh admission")
    ok("Reviewed schemas and revision guard sync, and the pinned tool produced a persisted Temporal ERP result")

    credential_url = ISSUER + f"/v1/identity/clients/{client_id}/credential"
    rotated = json_request(client, credential_url, 200, human_access, {"expectedRevision": 1, "revoke": False}, "PUT")
    assert token_for(secret)[0] in (400, 401)
    initialize(client, machine["access_token"], 401)
    status, replacement = token_for(rotated["secret"])
    assert status == 200
    initialize(client, replacement["access_token"], 200)
    assert request(client, "/connect/revoke", {"client_id": client_id, "client_secret": rotated["secret"],
                   "token": replacement["access_token"], "token_type_hint": "access_token"})[0] == 200
    initialize(client, replacement["access_token"], 401)
    status, replacement = token_for(rotated["secret"])
    assert status == 200
    json_request(client, credential_url, 204, human_access, {"expectedRevision": 2, "revoke": True}, "PUT")
    initialize(client, replacement["access_token"], 401)
    ok("Client credential rotation and live revocation")

    status, _, html = request(client, "/connect/logout")
    assert status == 200
    form = LoginForm()
    form.feed(html)
    assert request(client, "/connect/logout", {})[0] == 400
    assert request(client, "/connect/logout", form.fields)[0] in (200, 204, 302)
    assert token(client, grant_type="refresh_token", client_id="wionagent-web", refresh_token=human["refresh_token"])[0] == 400
    json_request(client, CONTROL + "/v1/organizations", 401, human_access)
    ok("CSRF-protected logout revokes access and refresh tokens")


def token_validation():
    """Requires an isolated secondary issuer backed by the same test key ring."""
    alternate = os.environ["WION_TEST_ERP_ALTERNATE_ISSUER"].rstrip("/")
    assert alternate != ISSUER
    client = browser()
    client_id = "erp-lifetime-" + uuid.uuid4().hex
    registration = json_request(client, ISSUER + "/v1/identity/clients", 200, get_human(client)["access_token"],
                                {"clientId": client_id, "organizationId": str(uuid.uuid4()), "projectId": str(uuid.uuid4()),
                                 "scope": "mcp_erp_read", "audience": "wionagent-erp"}, "POST", "register verifier client")
    fields = {"grant_type": "client_credentials", "client_id": client_id,
              "client_secret": registration["secret"], "scope": "mcp_erp_read"}
    status, _, body = request(client, alternate + "/connect/token", fields)
    assert status == 200
    issued_elsewhere = json.loads(body)["access_token"]
    assert jwt_claims(issued_elsewhere)["iss"].rstrip("/") == alternate
    initialize(client, issued_elsewhere, 401)
    ok("Token signed by the test key for a different issuer is rejected")

    status, issued = token(client, **fields)
    assert status == 200
    access = issued["access_token"]
    initialize(client, access, 200)
    expires = jwt_claims(access)["exp"]
    while time.time() <= expires:
        time.sleep(min(1, max(.05, expires - time.time())))
    initialize(client, access, 401)
    ok("Previously valid access token is rejected after its actual expiry")


if __name__ == "__main__":
    if sys.argv[1:] == ["--token-validation"]:
        token_validation()
    elif len(sys.argv) == 1:
        main()
    else:
        raise SystemExit("Usage: test_erp_mcp.py [--token-validation]")
