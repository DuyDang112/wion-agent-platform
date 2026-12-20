"""Synthetic HTTP demo: publish embedded collaboration, admit, poll, verify output.
No application CLI or DB connection. Use with isolated local Compose."""
import json
import os
import time
import urllib.request
import uuid

base = os.getenv("WION_API_URL", "http://127.0.0.1:8090").rstrip("/")
org = os.getenv("WION_ORG_ID", "10000000-0000-4000-8000-000000000001")
project = os.getenv("WION_PROJECT_ID", "10000000-0000-4000-8000-000000000002")
prefix = f"/v1/organizations/{org}/projects/{project}"

def request(method, path, role, body=None):
    token = os.getenv("WION_API_" + role.upper().replace("-", "_") + "_TOKEN", f"local-api-{role}-token-change-me-01")
    req = urllib.request.Request(base+path, method=method,
        headers={"Authorization": "Bearer "+token, "Content-Type": "application/json"},
        data=None if body is None else json.dumps(body).encode())
    with urllib.request.urlopen(req, timeout=15) as result:
        data = result.read()
        return json.loads(data) if data else None

bundle=request("GET",prefix+"/catalog/examples/order-agent-collaboration","editor")
request("POST",prefix+"/workflows/validate","editor",bundle)
published=request("POST",prefix+"/workflows/publish","publisher",bundle)
run=str(uuid.uuid4())
request("POST",prefix+"/runs","operator",{
    "runId":run,"deploymentId":published["deploymentId"],"budgetUsd":0.05,
    "input":{"orderId":"ORD-1001"}})
deadline=time.monotonic()+90
while time.monotonic()<deadline:
    result=request("GET",f"{prefix}/runs/{run}","operator")
    if result["status"] not in ("accepted","running","cancel_requested"):
        assert result["status"]=="completed", result["status"]
        assert result["modelCalls"]==3 and abs(result["spent"]-0.00552)<1e-9, result
        output=request("GET",f"{prefix}/runs/{run}/output","operator")
        assert output["citation"]=="refund-policy@1"
        print("Completed:",run,"model calls:",result["modelCalls"],"spent USD:",result["spent"])
        print(json.dumps(output,indent=2))
        break
    time.sleep(0.5)
else:
    raise TimeoutError("Run remains nonterminal; inspect through the API.")
