#!/usr/bin/env python3
"""Disposable v2.1 demo. Uses synthetic credentials, no real model calls."""
import json
import os
import time
import urllib.request
import uuid

BASE = os.getenv("WION_DEMO_BASE", "http://localhost:8090").rstrip("/")
AUTH = os.getenv("WION_DEMO_TOKEN", "local-api-platform-admin-token-change-me-01")
DEMO_MCP = os.getenv("WION_DEMO_MCP_ENDPOINT", "http://connector-demo:8080/mcp")
def call(method, route, body=None):
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(BASE + route, data=data, method=method,
        headers={"Authorization": "Bearer " + AUTH, "Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=15) as response:
        raw = response.read()
        return json.loads(raw) if raw else None
def guid():
    return str(uuid.uuid4())

org, project, server, connection, tool = [guid() for _ in range(5)]
o = "/v1/organizations/" + org
p = o + "/projects/" + project
call("POST", "/v1/organizations", {"id": org, "name": "v2.1 demonstration", "budgetUsd": 10})
call("POST", o + "/projects", {"id": project, "name": "Order support", "budgetUsd": 2})
call("PUT", o + "/model-providers/mock", {"expectedRevision": 1, "enabled": True})
model = "50000000-0000-4000-8000-000000000001"
call("POST", p + "/mcp/servers", {"id": server, "name": "ERP demo", "kind": "internal", "endpoint": DEMO_MCP})
call("PUT", p + "/mcp/connections/" + connection, {"serverId": server, "authMode": "bearer",
    "secret": "synthetic-demo-token", "enabled": True, "expectedRevision": 0})
def schema(fields):
    return json.dumps({"type": "object", "required": list(fields),
                       "properties": {k: {"type": v} for k, v in fields.items()}, "additionalProperties": False}, separators=(",", ":"))
order_in = schema({"orderId": "string"})
order_out = schema({"orderId": "string", "status": "string", "refundable": "boolean"})
advice_out = json.dumps({"type": "object", "required": ["decision", "reason"],
    "properties": {"decision": {"type": "string", "enum": ["eligible", "ineligible"]},
                  "reason": {"type": "string"}}, "additionalProperties": False}, separators=(",", ":"))
call("POST", p + "/mcp/tools", {"id": tool, "connectionId": connection, "name": "erp-lookup",
    "version": 1, "remoteName": "lookup_order", "description": "Read demonstration order",
    "inputSchema": order_in, "outputSchema": order_out, "authMode": "bearer"})
call("PUT", p + "/mcp/tools/" + tool + "/permission", {"enabled": True, "expectedRevision": 0})
workflow = {"name": "erp-agent-demo", "version": 1, "entrypoint": "lookup", "inputSchema": order_in,
    "maxModelCalls": 1, "maxCostUsd": 0.05, "nodes": [
        {"id": "lookup", "type": "tool", "uses": "erp-lookup@1", "next": "advice"},
        {"id": "advice", "type": "agent", "inputFrom": "lookup", "uses": "refund-advisor-demo@1", "next": "done"},
        {"id": "done", "type": "end", "inputFrom": "advice", "outcome": "completed"}]}
agent = {"name": "refund-advisor-demo", "kind": "agent", "version": 1,
    "instruction": "Return refund advice only; human review required.", "inputSchema": order_out,
    "outputSchema": advice_out, "modelVersionId": model}
deployment = call("POST", p + "/workflows/publish", {"workflow": workflow, "agents": [agent], "provider": "mock"})["deploymentId"]
run = guid()
call("POST", p + "/runs", {"runId": run, "deploymentId": deployment, "budgetUsd": .05, "input": {"orderId": "ORD-1001"}})
for _ in range(90):
    result = call("GET", p + "/runs/" + run)
    if result["status"] not in ("accepted", "running", "cancel_requested"):
        assert result["status"] == "completed", result
        print(json.dumps({"org": org, "project": project, "deployment": deployment, "run": run,
                          "status": result["status"], "spent": result["spent"]}, indent=2))
        break
    time.sleep(1)
else:
    raise TimeoutError("run did not complete")
