# v2.1 preview validation status

The v2.0 archive was restored byte-for-byte. Its historical test output lives
in [validation-v2.0](../validation-v2.0/README.md), not as evidence for v2.1.

This source candidate has NOT been compiled, restored or run against PostgreSQL,
Temporal, Microsoft Agent Framework, OpenIddict or real providers. This workspace
lacked .NET SDK, Docker, PostgreSQL, Temporal and access to the SDK/NuGet downloads.
See the static-check report generated alongside this file.

Required release gates:

- Restore new Identity.Api dependency graph; commit its generated lockfile.
- Build the entire solution and run existing workflow/runtime tests.
- Execute all E2E tests on PostgreSQL 17 and Temporal.
- Execute real OpenIddict protocol smoke including Control Plane JWT validation.
- Run MCP TLS OAuth/CC tests with an actual authorized internal resource server,
  and provider-specific external compatibility tests. Verify secret revocation
  and send-once under worker kill/duplicate activities.
- Validate actual OpenAI/Anthropic/local prices, usage, model identity and limits
  with a bounded test budget.
- Do not deploy this candidate to production until the gates pass.
