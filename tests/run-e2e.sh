#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
docker compose -f compose.test.yaml up -d --wait postgres temporal
docker compose -f compose.test.yaml run --rm --no-deps temporal-namespace
docker compose -f compose.test.yaml exec -T \
  -e WION_RUNTIME_PASSWORD=wion-runtime-local -e WION_CONTROL_PASSWORD=wion-control-local \
  postgres psql -X -U wion -d wionagent_e2e < deploy/postgres/provisioning/local-roles.sql
export WION_TEST_E2E=true
export WION_TEST_INITIALIZE="${WION_TEST_INITIALIZE:-true}"
export WION_TEST_ADMIN_CONNECTION="Host=127.0.0.1;Port=${WION_TEST_POSTGRES_PORT:-55434};Database=wionagent_e2e;Username=wion;Password=wion-test-local;Timeout=5;Command Timeout=5"
export WION_TEST_CONNECTION="Host=127.0.0.1;Port=${WION_TEST_POSTGRES_PORT:-55434};Database=wionagent_e2e;Username=wion_runtime;Password=wion-runtime-local;Timeout=5;Command Timeout=5"
export WION_TEST_TEMPORAL_ADDRESS="127.0.0.1:${WION_TEST_TEMPORAL_PORT:-57235}"
dotnet test tests/WionAgent.Execution.E2E.Tests -c "${CONFIGURATION:-Debug}" --no-build --no-restore --logger 'console;verbosity=normal' "$@"
