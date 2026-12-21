# v2.3 refactor validation

## Phase 0 — v2.2 baseline

Baseline revision `345d5ff14c7f55ff37da1681c7d2ec0b96c2761d` matched `origin/main`.
The checkout contains the v2.2 MCP and OpenIddict implementation. Its prior
[validation report](../validation-v2.2/README.md) is separate from these results.

The run used .NET SDK 10.0.405 under the `global.json` 10.0.100/latestFeature pin,
Docker 29.10.1, Compose 5.8.1, PostgreSQL 17.4 and Temporal CLI image 1.9.1
(server 1.32.0). Locked packages include Temporalio 1.23.0, Npgsql 10.0.0,
OpenIddict 7.10.0 and MCP ASP.NET Core 1.4.0. The aggregate SHA-256 of
`git ls-files '*packages.lock.json' | xargs sha256sum` for the 25 unchanged
baseline lockfiles is `4495e6e1eefd909b60c2d166e631b5ad2f52bb9ce39b73f28b86abfb3e17ddca`.

| Check | Observed result |
| --- | --- |
| `dotnet restore WionAgent.sln --locked-mode` | Passed with all 25 projects restored. |
| `dotnet build WionAgent.sln -c Release --no-restore` | Passed with zero warnings and errors. |
| Release workflow and runtime unit suites | 59 and 17 passed respectively. Zero failures or skips. |
| `CONFIGURATION=Release bash tests/run-e2e.sh` | 91 passed against fresh PostgreSQL and Temporal. Zero failures or skips. Includes worker kills after claims, duplicate dispatch, approvals, shared worker topology, IAM and reconciliation. |
| Combined Compose build and startup | Control Plane, Identity API, ERP and order samples, PostgreSQL, Temporal and five workers healthy. Bootstrap exited successfully. |
| OpenIddict protocol and protected ERP MCP smoke | Both passed with Control Plane and ERP resource validation, including client rotation, revocation, duplicate admission and persisted execution output. |
| Local-auth Compose demos | Standard, multi-tenant and enterprise governance demos passed. |
| Fresh database permissions | Model catalog and provider/MCP SQL checks passed. |
| Focused Temporal notification rerun after adding replay assertions | Six passed, including in-memory replay of both live approval waits and the completed Signal and Update histories. |

The preflight updates the E2E runner to honor `CONFIGURATION` while retaining
its Debug default. Historical v1.9 verification was waived by the user. The
v2.2 baseline uses mock models and synthetic MCP/HTTP services.

### Compatibility fixtures

The [dag-v1 plan](fixtures/dag-v1.plan.json) and [dag-v2 plan](fixtures/dag-v2.plan.json)
preserve the exact published bytes. The [dag-v2 manifest](fixtures/dag-v2.manifest.json)
was reconstructed from separately selected version UUIDs and hex digests, the
checked-in queue contract and the verified compiled plan. Its exact SHA-256
matched the published manifest.

| Fixture | SHA-256 |
| --- | --- |
| `dag-v1.plan.json` | `a38bc373a8024f43a7674ba9c6bb81ba65defe9c1b1855652c5a5b059ea44718` |
| `dag-v2.plan.json` | `6ae53062028461903c525ffd5a4b9cf16adcf55b4cc4d0e35834a92235bc6320` |
| `dag-v2.manifest.json` | `29d2fd7664b94276bb36d749a582feeb13411266d3fa8a190f01ca0825b62cfd` |

The actual histories remain in the isolated Temporal server. The checked-in
event projections contain only event sequence and type. Automatic approval
review rejected exporting full history payloads and the raw stored manifest.
The [approval-wait projection](fixtures/approval-wait.events.txt) ends at the
first timer of the [completed approval](fixtures/approval.events.txt).

| Scenario | Synthetic workflow ID | Temporal run ID |
| --- | --- | --- |
| Approval wait and completed approval | `wionagent/83e30858b13f44a5b60b19bb813386ba/e6d8508e317c42278fa62a5bb0ea0367/01d7f45e67d04c0290a06077a2218c93` | `01a296e9-7a65-7e07-83a7-39aca60b0cd2` |
| [Uncertain mutation](fixtures/uncertain-tool.events.txt) | `wionagent/d40a9ab8d35246b1971cdca905a66c2a/70769f642d90404fb322608d84d27f14/67a71ff5259c4732b8c30a4260a1ca2a` | `01a296e8-39e1-7f3f-a335-6860454b4db1` |
| Pending model ledger | `wionagent/d40a9ab8d35246b1971cdca905a66c2a/70769f642d90404fb322608d84d27f14/6d1e015ecb774920a8aa9e2e2e835d33` | `01a296e8-7909-778c-98b9-3fb7cd6d286e` |

The uncertain receipt at step `record` has capability version
`277c03fd-faf3-3c81-416b-3662ed6ab0a8`, invocation
`247a1ce6-a9aa-b62e-7f81-4abf17704b55`, dispatch attempt 1, and action key
`wion:d40a9ab8d35246b1971cdca905a66c2a:70769f642d90404fb322608d84d27f14:67a71ff5259c4732b8c30a4260a1ca2a:247a1ce6a9aab62e7f814abf17704b55`.
The separate pending-ledger run has two `UnknownOutcome` calls with accounting
`pending`. The two UTC December 2026 reservations are 0.00768 USD each with
zero usage settled. Both pin price version `60000000-0000-4000-8000-000000000001`.
