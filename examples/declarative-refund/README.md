# Declarative refund review

This local demo uses a synthetic HTTP order lookup, a bounded eligibility rule,
and the existing Temporal approval gate. It runs through the Control Plane APIs
with the trusted order handler module disabled in the Task Worker.

From the repository root, use an unused Compose project and a disposable token.

```bash
export WION_DEMO_TASK_TOKEN='local-synthetic-connector-token-change-me'
docker compose -p wionagent-refund-demo -f compose.yaml -f examples/declarative-refund/compose.yaml up -d --build --wait
python3 examples/declarative-refund/demo.py
```

The API is at `http://127.0.0.1:8090` and Temporal UI is at
`http://127.0.0.1:8233`. The order service is reachable only on the Compose
network. Swagger is available at [the local Control Plane](http://127.0.0.1:8090/swagger/).
The script creates a new organization and project, publishes the approved
HTTP connection and operation, writes the bearer credential through the vault
endpoint, and publishes exact task drafts and workflow pins. It checks approved,
rejected, ineligible, and expired routes. Each run requires a confirmed HTTP
receipt and zero model requests and ledger entries. The mock-model entitlement
is provisioned because the existing manifest retains model metadata for every
workflow.

For authenticated MCP, use the current [OpenIddict and ERP stack](../../docs/V2.2.md#deployment-and-examples)
with this directory's Compose overlay and the disposable connector token.
Run the existing ERP smoke with the declarative node alias.

```bash
python3 tests/smoke/test_erp_mcp.py --task-alias
```

The MCP variant uses the exact registry version and verifies its receipt,
resource-server checks and live revocation. New HTTP and pure task exposure to
agents is disabled. Existing approved read-only MCP and static agent functions
continue to use the metered function path.

To stop and remove only the disposable demo containers, run the same Compose
project and file arguments with `down`. Append `-v` only to discard that
demo's synthetic databases and Temporal state.
