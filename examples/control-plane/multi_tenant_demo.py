"""Create and exercise two organizations through one running API and worker fleet."""
import json
import os
import time
import urllib.error
import urllib.request
import uuid

base = os.getenv("WION_API_URL", "http://127.0.0.1:8090").rstrip("/")

def request(method, path, role="platform-admin", body=None, expected=200):
    token = os.getenv("WION_API_" + role.upper().replace("-", "_") + "_TOKEN",
                      f"local-api-{role}-token-change-me-01")
    req = urllib.request.Request(base + path, method=method,
          headers={"Authorization": "Bearer " + token, "Content-Type": "application/json"},
          data=None if body is None else json.dumps(body).encode())
    try:
        with urllib.request.urlopen(req, timeout=15) as res:
            assert res.status == expected, (res.status, expected)
            data = res.read()
            return json.loads(data) if data else None
    except urllib.error.HTTPError as exc:
        if exc.code == expected:
            return None
        raise RuntimeError(f"HTTP {exc.code}: {exc.read().decode()}") from exc

project, run = str(uuid.uuid4()), str(uuid.uuid4())
prefixes = []
for name in ("Commerce", "Support"):
    org = str(uuid.uuid4())
    root = "/v1/organizations"
    request("POST", root, body={"id": org, "name": name, "budgetUsd": 100}, expected=201)
    request("POST", f"{root}/{org}/projects",
            body={"id": project, "name": "Order management", "budgetUsd": 10}, expected=201)
    prefix = f"{root}/{org}/projects/{project}"
    prefixes.append(prefix)
    bundle = request("GET", prefix + "/catalog/examples/order-agent-collaboration")
    deployment = request("POST", prefix + "/workflows/publish", body=bundle)["deploymentId"]
    request("POST", prefix + "/runs", body={"runId": run, "deploymentId": deployment,
            "budgetUsd": 0.05, "input": {"orderId": "ORD-1001"}}, expected=202)

for prefix in prefixes:
    deadline = time.monotonic() + 90
    while time.monotonic() < deadline:
        status = request("GET", f"{prefix}/runs/{run}")
        if status["status"] not in ("accepted", "running", "cancel_requested"):
            assert status["status"] == "completed", status
            assert status["modelCalls"] == 3 and abs(status["spent"] - .00552) < 1e-9
            print(prefix, status["status"], status["modelCalls"], status["spent"])
            break
        time.sleep(.5)
    else:
        raise TimeoutError("Run did not reach terminal status.")

a,b = prefixes
request("PUT", a + "/members", body={"subject": "local:reader", "role": "reader"}, expected=204)
request("GET", f"{a}/runs/{run}", role="reader")
request("GET", f"{b}/runs/{run}", role="reader", expected=403)
request("PUT", a + "/members", body={"subject": "local:reader", "role": None}, expected=204)
request("GET", f"{a}/runs/{run}", role="reader", expected=403)
print("Multi-tenant demo passed: same project/run IDs, isolated usage, both completed, access revoked.")
