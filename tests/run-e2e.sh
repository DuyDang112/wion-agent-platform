#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."

mode=${1:-}
if [[ $# -gt 1 || ( -n "$mode" && "$mode" != --erp && "$mode" != --browser ) ]]; then
  printf 'Usage: %s [--erp|--browser]\n' "$0" >&2
  exit 2
fi

reservation=$(mktemp -d "${TMPDIR:-/tmp}/wion-full-XXXXXXXX")
project=${reservation##*/}
project=${project,,}
compose=(docker compose -p "$project" -f compose.yaml)
if [[ "$mode" == --erp ]]; then
  compose+=(-f compose.erp.yaml)
elif [[ "$mode" == --browser ]]; then
  compose+=(--profile connector-demo)
fi

random_secret() { openssl rand -hex 24; }
loopback_port() { python3 -c 'import socket; s = socket.socket(); s.bind(("127.0.0.1", 0)); print(s.getsockname()[1])'; }

export WION_INFRA_DATABASE=wionagent_e2e WION_TEMPORAL_NAMESPACE="$project"
export WION_CONTROL_CONSOLE_PORT="${WION_TEST_CONSOLE_PORT:-$(loopback_port)}"
export WION_CONTROL_PORT=0 WION_TEMPORAL_PORT=0 WION_TEMPORAL_UI_PORT=0 WION_ERP_PORT=0
export WION_WORKER_SHARD_COUNT=1 WION_WORKER_SHARD_INDEX=0 WION_IDENTITY_SEED_USERNAME=admin
export COMPOSE_PROFILES='' WION_TASK_QUEUES=all
export WION_IDENTITY_SEED_SUBJECT=local:full-stack-admin WION_IDENTITY_ADMIN_SUBJECTS=local:full-stack-admin
export WION_IDENTITY_MCP_CLIENTS_JSON='[]'
export WION_ENABLE_OPENAI=false WION_ENABLE_ANTHROPIC=false WION_LOCAL_LLM_ENDPOINT='' WION_MOCK_FAULT=''
if [[ "$mode" == --browser ]]; then
  export WION_TEST_RECONCILIATION_FIXTURE="$reservation/reconciliation.json"
  export WION_ENABLE_MUTATIONS=true
  export WION_TASK_HTTP_ORIGINS=http://connector-demo:8080 WION_TASK_ALLOW_LOCAL_HTTP=true
fi
export WION_INFRA_POSTGRES_PASSWORD="$(random_secret)" WION_TEMPORAL_DB_PASSWORD="$(random_secret)"
export WION_IDENTITY_DB_PASSWORD="$(random_secret)" WION_IDENTITY_RUNTIME_DB_PASSWORD="$(random_secret)"
export WION_IDENTITY_SEED_PASSWORD="Aa1!$(random_secret)"
export WION_API_INTROSPECTION_SECRET="$(random_secret)" WION_ERP_INTROSPECTION_SECRET="$(random_secret)"
export WION_ARTIFACT_KEY_BASE64="$(openssl rand -base64 32)" WION_CREDENTIAL_KEY_BASE64="$(openssl rand -base64 32)"
for pool in TASK AGENT OPERATOR DISPATCH; do
  export "WION_${pool}_TOKEN=$(random_secret)"
done

cleanup() {
  local status=$?
  trap - EXIT
  if (( status != 0 )); then
    "${compose[@]}" ps -a >&2 || true
  fi
  "${compose[@]}" down --volumes --rmi local || status=1
  if [[ -n ${WION_TEST_RECONCILIATION_FIXTURE:-} && "$mode" == --browser && -f "$WION_TEST_RECONCILIATION_FIXTURE" ]]; then
    unlink "$WION_TEST_RECONCILIATION_FIXTURE"
  fi
  rmdir "$reservation"
  exit "$status"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

"${compose[@]}" up -d --build --wait --wait-timeout 150
export WION_TEST_IDENTITY_ISSUER="http://127.0.0.1:$WION_CONTROL_CONSOLE_PORT"
export WION_TEST_IDENTITY_REDIRECT="$WION_TEST_IDENTITY_ISSUER/console/callback"
export WION_TEST_OIDC_CONTROL_BASE_URL="$WION_TEST_IDENTITY_ISSUER"

python3 tests/smoke/test_full_stack.py "${compose[@]}"
python3 tests/smoke/test_openiddict.py
if [[ "$mode" == --erp || "$mode" == --browser ]]; then
  web=src/ControlPlane.Web
  if [[ ! -d "$web/node_modules/playwright-core" ]]; then
    npm --prefix "$web" ci --no-audit --no-fund
  fi
  if [[ -z ${WION_CONSOLE_TEST_BROWSER:-} ]] && command -v google-chrome >/dev/null; then
    export WION_CONSOLE_TEST_BROWSER="$(command -v google-chrome)"
  fi
  export WION_CONSOLE_TEST_URL="$WION_TEST_IDENTITY_ISSUER/"
fi
if [[ "$mode" == --erp ]]; then
  WION_TEST_OIDC_CONTROL_BASE_URL="http://$("${compose[@]}" port control-plane-host 8080)" \
    WION_TEST_ERP_BASE_URL="http://$("${compose[@]}" port erp-demo 8080)" python3 tests/smoke/test_erp_mcp.py
  node src/ControlPlane/Tests/Browser/mcp-smoke.mjs
elif [[ "$mode" == --browser ]]; then
  node src/ControlPlane/Tests/Browser/console-smoke.mjs
  python3 tests/smoke/reconciliation_fixture.py "${compose[@]}"
fi
