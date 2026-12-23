#!/usr/bin/env bash
set -euo pipefail

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)
tests_dir="$root/src/IdentityPlane/tests"
if [[ ${1:-} != --on-postgres ]]; then
  exec bash "$root/tests/with-infrastructure.sh" postgres bash "$tests_dir/run.sh" --on-postgres
fi

project=${WION_TEST_COMPOSE_PROJECT:?Start the disposable PostgreSQL runner first}
compose=(docker compose -p "$project" -f "$root/src/IdentityPlane/compose.identity.plane.yaml")
services=(identity-api identity-provision identity-grants identity-migrations identity-database)

export WION_IDENTITY_PORT="${WION_TEST_IDENTITY_PORT:-$(python3 -c 'import socket; s = socket.socket(); s.bind(("127.0.0.1", 0)); print(s.getsockname()[1])')}"
export WION_TEST_IDENTITY_ISSUER="http://127.0.0.1:$WION_IDENTITY_PORT"
export WION_TEST_IDENTITY_REDIRECT=http://127.0.0.1:8091/callback
export WION_IDENTITY_REDIRECT_URI="$WION_TEST_IDENTITY_REDIRECT"
export WION_IDENTITY_DB_PASSWORD="owner-$(python3 -c 'import secrets; print(secrets.token_hex(24))')"
export WION_IDENTITY_RUNTIME_DB_PASSWORD="runtime-$(python3 -c 'import secrets; print(secrets.token_hex(24))')"
export WION_IDENTITY_SEED_SUBJECT=local:phase2-test-admin
export WION_IDENTITY_SEED_USERNAME=admin
export WION_IDENTITY_SEED_PASSWORD="Aa1!$(python3 -c 'import secrets; print(secrets.token_hex(24))')"
export WION_IDENTITY_ADMIN_SUBJECTS="$WION_IDENTITY_SEED_SUBJECT"
export WION_IDENTITY_MCP_CLIENTS_JSON='[]'
export WION_ERP_INTROSPECTION_SECRET="$(python3 -c 'import secrets; print(secrets.token_hex(32))')"
export WION_API_INTROSPECTION_SECRET="$(python3 -c 'import secrets; print(secrets.token_hex(32))')"

cleanup() {
  local status=$?
  trap - EXIT
  "${compose[@]}" rm --stop --force --volumes "${services[@]}" || status=1
  local keys="${project}_identity-keys"
  if docker volume inspect "$keys" >/dev/null 2>&1; then
    docker volume rm "$keys" || status=1
  fi
  local service image
  for service in identity-api identity-migrations identity-provision; do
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
if ! "${compose[@]}" up -d --build --no-recreate --wait --wait-timeout 120 identity-api; then
  "${compose[@]}" logs --tail 50 "${services[@]}" >&2
  exit 1
fi

test "$("${compose[@]}" ps -q postgres)" = "$postgres"
test "$("${compose[@]}" ps --status running --services | sort)" = $'identity-api\npostgres'

identity_history() {
  "${compose[@]}" exec -T postgres psql -XAt -v ON_ERROR_STOP=1 -U wion -d wion_identity <<'SQL'
SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId";
SQL
}
migrations=$(identity_history)
test -n "$migrations"
python3 "$tests_dir/test_identity.py" "${compose[@]}"
test "$(identity_history)" = "$migrations"

actual=$("${compose[@]}" exec -T postgres psql -XAt -v ON_ERROR_STOP=1 -U wion -d "$WION_INFRA_DATABASE" <<'SQL'
SELECT to_regclass('public."__EFMigrationsHistory"') IS NULL;
SQL
)
test "$actual" = t

actual=$(PGPASSWORD="$WION_IDENTITY_RUNTIME_DB_PASSWORD" "${compose[@]}" exec -T -e PGPASSWORD postgres \
  psql -XAt -v ON_ERROR_STOP=1 -h postgres -U wion_identity_runtime -d wion_identity <<'SQL'
SELECT current_user = 'wion_identity_runtime'
   AND NOT has_schema_privilege(current_user, 'public', 'CREATE')
   AND NOT has_database_privilege(current_user, current_database(), 'CREATE')
   AND NOT has_table_privilege(current_user, 'public."__EFMigrationsHistory"', 'SELECT, INSERT, UPDATE, DELETE')
   AND (SELECT count(*) FROM public."AspNetUsers" WHERE "Id" = 'local:phase2-test-admin') = 1
   AND (SELECT count(*) FROM public."OpenIddictApplications" WHERE "ClientId" = 'wionagent-identity-console') = 1;
SQL
)
test "$actual" = t
printf 'PASS: Identity runtime is DML-only, provisioning persisted, and the platform database has separate history.\n'
