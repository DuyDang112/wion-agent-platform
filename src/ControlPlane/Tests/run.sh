#!/usr/bin/env bash
set -euo pipefail

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)
tests_dir="$root/src/ControlPlane/Tests"
web="$root/src/ControlPlane.Web"
if [[ ${1:-} != --on-platform ]]; then
  if [[ ! -d "$web/node_modules/playwright-core" ]]; then
    npm --prefix "$web" ci --no-audit --no-fund
  fi
  exec bash "$root/tests/with-infrastructure.sh" platform bash "$tests_dir/run.sh" --on-platform "$@"
fi
shift

project=${WION_TEST_COMPOSE_PROJECT:?Start the disposable platform runner first}
compose=(docker compose -p "$project" -f "$root/src/ControlPlane/compose.control.plane.yaml" -f "$tests_dir/compose.test.yaml")
services=(console control-plane-host platform-provisioning)
export WION_CONTROL_PORT=0 WION_CONTROL_CONSOLE_PORT=0
export WION_AUTH_MODE=local WION_BOOTSTRAP_LOCAL_MEMBERS=true WION_WORKER_SHARD_COUNT=1
export WION_ORG_ID=10000000-0000-4000-8000-000000000001 WION_PROJECT_ID=10000000-0000-4000-8000-000000000002
export WION_TASK_ALLOW_LOCAL_HTTP=true WION_TASK_HTTP_ORIGINS=http://connector-demo:8080
export WION_CREDENTIAL_KEY_ID=control-suite WION_ARTIFACT_KEY_ID=control-suite
export WION_CREDENTIAL_KEY_BASE64="$(openssl rand -base64 32)"
export WION_ARTIFACT_KEY_BASE64="$(openssl rand -base64 32)"
for role in API_PLATFORM_ADMIN API_EDITOR API_PUBLISHER API_READER API_OPERATOR AGENT TASK OPERATOR DISPATCH; do
  export "WION_${role}_TOKEN=$(openssl rand -hex 24)"
done

cleanup() {
  local status=$?
  trap - EXIT
  "${compose[@]}" rm --stop --force --volumes "${services[@]}" || status=1
  local service image
  for service in "${services[@]}"; do
    image="$project-$service:latest"
    if docker image inspect "$image" >/dev/null 2>&1; then
      docker image rm "$image" || status=1
    fi
  done
  exit "$status"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

postgres=$("${compose[@]}" ps -q postgres)
test -n "$postgres"
if ! "${compose[@]}" up -d --build --no-recreate --wait --wait-timeout 120 console; then
  "${compose[@]}" logs --tail 45 "${services[@]}" >&2
  exit 1
fi

test "$("${compose[@]}" ps -q postgres)" = "$postgres"
test "$("${compose[@]}" ps --status running --services | sort)" = $'console\ncontrol-plane-host\npostgres'
api=$("${compose[@]}" port control-plane-host 8080)
console=$("${compose[@]}" port console 8080)
export WION_TEST_CONTROL=true WION_TEST_CONTROL_BASE_URL="http://$api/" WION_CONSOLE_TEST_URL="http://$console/"
test_filter=(--filter 'Environment=Compose')
for argument in "$@"; do
  if [[ $argument == --filter || $argument == --filter=* ]]; then
    test_filter=()
    break
  fi
done
dotnet test "$tests_dir/WionAgent.ControlPlane.IntegrationTests" -c "${CONFIGURATION:-Debug}" \
  --no-build --no-restore "${test_filter[@]}" "$@"
if [[ -z ${WION_CONSOLE_TEST_BROWSER:-} ]] && command -v google-chrome >/dev/null; then
  export WION_CONSOLE_TEST_BROWSER="$(command -v google-chrome)"
fi
node "$tests_dir/Browser/control-smoke.mjs"
