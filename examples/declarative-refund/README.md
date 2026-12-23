# Declarative refund demo

This local demo uses the Control Plane APIs and runs on the Agent and Task
Workers. The trusted order handler module is disabled in this Compose profile.

| Definition | Workflow node | Worker |
| --- | --- | --- |
| [Order lookup](order-lookup.yaml) | `type: task`, published `kind: http` | Task Worker |
| [Refund eligibility](refund-eligibility.yaml) | `type: task`, published `kind: rule` | Task Worker |
| [Refund reviewer](review-agent.yaml) | `type: agent` | Agent Worker |

The workflow uses `uses: name@version` to reference a definition. The Task
Worker selects its executor using the immutable `kind` of the pinned task.

From the repository root, use an unused Compose project and a disposable token.

```bash
export WION_DEMO_TASK_TOKEN='local-synthetic-connector-token-change-me'
docker compose -p wionagent-task-pool-demo -f compose.yaml -f examples/declarative-refund/compose.yaml up -d --build --wait
python3 examples/declarative-refund/demo.py
```

The API is at `http://127.0.0.1:8090` and Temporal UI is at
`http://127.0.0.1:8233`. The order service is reachable only on the Compose
network. The runner signs in to OpenIddict through the default console
origin. If customized, use the same `WION_CONTROL_CONSOLE_PORT` and
`WION_IDENTITY_SEED_PASSWORD` as Compose. Swagger is available at [the local Control Plane](http://127.0.0.1:8090/swagger/).
The script creates a project, publishes the HTTP connection and operation,
stores the connector credential in the vault, and publishes and grants the
exact task versions. It uses those same task pins in both workflows.

- [Task-only workflow](workflow.yaml) checks approved, rejected, ineligible,
  and expired routes. Each run verifies a confirmed HTTP receipt and zero
  model calls or ledger entries.
- [Agent and Task workflow](review-workflow.yaml) passes the rule output to the
  Agent Worker for one metered mock call when the order is eligible. Ineligible
  orders finish with zero model calls. The reviewer gives advice only.

For `kind: mcp`, start the [OpenIddict and ERP stack](../../docs/V2.2.md#deployment-and-examples)
and run the protected MCP smoke.

```bash
python3 tests/smoke/test_erp_mcp.py
```

The smoke verifies an exact registered MCP capability, a confirmed receipt,
one authorized downstream lookup across duplicate admissions, and live
revocation.

To stop and remove only the disposable demo containers, run the same Compose
project and file arguments with `down`. Append `-v` only to discard that
demo's synthetic databases and Temporal state.
