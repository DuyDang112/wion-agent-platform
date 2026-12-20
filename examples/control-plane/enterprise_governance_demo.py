"""Local HTTP-only demo. No secrets printed, no real LLM calls, no management CLI."""
import datetime
import json
import os
import time
import urllib.error
import urllib.request
import uuid

BASE = os.getenv("WION_API_URL", "http://127.0.0.1:8090").rstrip("/")
ADMIN = os.getenv("WION_API_PLATFORM_ADMIN_TOKEN", "local-api-platform-admin-token-change-me-01")

def call(method, path, body=None, token=ADMIN, expected=200):
    req = urllib.request.Request(BASE + path, method=method,
        headers={"Authorization": "Bearer " + token, "Content-Type": "application/json"},
        data=None if body is None else json.dumps(body).encode())
    try:
        with urllib.request.urlopen(req, timeout=15) as response:
            code, raw = response.status, response.read()
    except urllib.error.HTTPError as error:
        code, raw = error.code, error.read()
    assert code == expected, (method, path, code, expected)
    return json.loads(raw) if raw else None

org, project, role, account, run = (str(uuid.uuid4()) for _ in range(5))
org_path = "/v1/organizations/" + org
p = org_path + "/projects/" + project
g = p + "/governance"
call("POST", "/v1/organizations", {"id": org, "name": "Enterprise demo", "budgetUsd": 10}, expected=201)
call("POST", org_path + "/projects", {"id": project, "name": "Orders", "budgetUsd": 5}, expected=201)
call("PUT", g + "/roles/" + role, {"name": "Order automation", "permissions": ["read", "operate"], "expectedRevision": 0})
issued = call("POST", g + "/service-accounts", {"id": account, "name": "order-bot", "roleId": role, "lifetimeDays": 7})
token = issued["token"]
call("GET", p + "/settings", token=token)
call("GET", g + "/service-accounts", token=token, expected=403)
month = datetime.datetime.now(datetime.timezone.utc).date().replace(day=1).isoformat()
call("PUT", org_path + "/budget/monthly", {"month": month, "limitUsd": .05, "expectedRevision": 0}, expected=204)
# Catalog is global: reuse the same immutable version on repeated demo runs.
versions = call("GET", "/v1/platform/model-versions?limit=100")
model = next((m for m in versions if m["model"]["provider"] == "mock"
    and m["price"]["inputUsdPerToken"] == .000002 and m["price"]["outputUsdPerToken"] == .000004
    and m["price"].get("cachedInputUsdPerToken") == 0), None)
if model is None:
    model = call("POST", "/v1/platform/model-versions", {"provider": "mock", "inputUsdPerToken": .000002,
        "outputUsdPerToken": .000004, "cachedInputUsdPerToken": 0})
for scope in (org_path, p):
    call("PUT", scope + "/model-entitlements/" + model["id"], {"expectedRevision": 0, "enabled": True}, expected=204)
bundle = call("GET", p + "/catalog/examples/order-agent-collaboration")
bundle["modelVersionId"] = model["id"]
deployment = call("POST", p + "/workflows/publish", bundle)["deploymentId"]
request = {"runId": run, "deploymentId": deployment, "budgetUsd": .05, "input": {"orderId": "ORD-1001"}}
call("POST", p + "/runs", request, token=token, expected=202)
deadline = time.monotonic() + 90
while time.monotonic() < deadline:
    observed = call("GET", p + "/runs/" + run, token=token)
    if observed["status"] not in ("accepted", "running", "cancel_requested"):
        break
    time.sleep(.5)
else:
    raise TimeoutError("Run did not terminate")
assert observed["status"] == "completed", observed["status"]
assert observed["modelCalls"] == 3 and abs(observed["spent"] - .001104) < 1e-9
budget = call("GET", p + "/finops/monthly?month=" + month, token=token)
assert abs(budget["spentUsd"] - observed["spent"]) < 1e-9 and budget["reservedUsd"] == 0
call("PUT", p + "/model-entitlements/" + model["id"], {"expectedRevision": 1, "enabled": False}, expected=204)
call("POST", p + "/runs", request, token=token, expected=202)  # receipt, not a new model call
call("POST", p + "/runs", dict(request, runId=str(uuid.uuid4())), token=token, expected=403)
issued2 = call("POST", g + "/service-accounts/" + account + "/rotate", {"expectedRevision": 1, "lifetimeDays": 7})
call("GET", p + "/settings", token=token, expected=401)
call("GET", p + "/operations", token=issued2["token"])
call("POST", g + "/service-accounts/" + account + "/revoke", {"expectedRevision": 2, "lifetimeDays": 0})
call("GET", p + "/settings", token=issued2["token"], expected=401)
print("Enterprise demo passed:", run, "calls:", observed["modelCalls"], "USD:", observed["spent"])
