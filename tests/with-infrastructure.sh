#!/usr/bin/env bash
set -euo pipefail

if [[ $# -lt 2 || ! $1 =~ ^(postgres|platform|temporal)$ ]]; then
  printf 'Usage: %s {postgres|platform|temporal} COMMAND [ARG ...]\n' "$0" >&2
  exit 2
fi
mode=$1
shift

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
reservation=$(mktemp -d "${TMPDIR:-/tmp}/wion-test-XXXXXXXX")
project=${reservation##*/}
project=${project,,}
compose=(docker compose -p "$project" -f "$root/compose.test.yaml")

export WION_TEST_COMPOSE_PROJECT="$project"
export WION_INFRA_DATABASE="wionagent_e2e_${project##*-}"
export WION_INFRA_POSTGRES_PASSWORD=wion-test-local
export WION_TEMPORAL_DB_PASSWORD=wion-temporal-test-local
export WION_TEMPORAL_NAMESPACE="$project"
export WION_TEST_POSTGRES_PORT="${WION_TEST_POSTGRES_PORT:-0}"
export WION_TEST_TEMPORAL_PORT="${WION_TEST_TEMPORAL_PORT:-0}"

cleanup() {
  local status=$?
  trap - EXIT
  if ! "${compose[@]}" down --volumes --rmi local; then
    printf 'Could not remove Compose project %s\n' "$project" >&2
    if (( status == 0 )); then
      status=1
    fi
  fi
  rmdir "$reservation"
  exit "$status"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

if [[ $mode == postgres ]]; then
  "${compose[@]}" up -d --wait --wait-timeout 120 postgres
else
  jobs=(database-migrations)
  if [[ $mode == temporal ]]; then
    jobs+=(temporal-namespace)
  fi

  "${compose[@]}" up -d --build "${jobs[@]}"
  for job in "${jobs[@]}"; do
    if ! "${compose[@]}" wait "$job"; then
      "${compose[@]}" logs "$job" >&2
      exit 1
    fi
  done
fi

postgres_endpoint=$("${compose[@]}" port postgres 5432)
export WION_TEST_POSTGRES_PORT="${postgres_endpoint##*:}"
connection="Host=127.0.0.1;Port=$WION_TEST_POSTGRES_PORT;Database=$WION_INFRA_DATABASE;Timeout=5;Command Timeout=5"
export WION_TEST_ADMIN_CONNECTION="$connection;Username=wion;Password=$WION_INFRA_POSTGRES_PASSWORD"

if [[ $mode != postgres ]]; then
  export WION_TEST_CONNECTION="$connection;Username=wion_runtime;Password=wion-runtime-local"
  export WION_TEST_CONTROL_CONNECTION="$connection;Username=wion_control;Password=wion-control-local"
fi

if [[ $mode == temporal ]]; then
  temporal_endpoint=$("${compose[@]}" port temporal 7233)
  export WION_TEST_TEMPORAL_ADDRESS="$temporal_endpoint"
  export WION_TEST_TEMPORAL_PORT="${WION_TEST_TEMPORAL_ADDRESS##*:}"
  export WION_TEST_TEMPORAL_NAMESPACE="$WION_TEMPORAL_NAMESPACE"
fi

"$@"
