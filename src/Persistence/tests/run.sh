#!/usr/bin/env bash
set -euo pipefail

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)
export WION_TEST_PERSISTENCE=true
exec bash "$root/tests/with-infrastructure.sh" platform \
  dotnet test "$root/src/Persistence/tests/WionAgent.Persistence.IntegrationTests" \
  -c "${CONFIGURATION:-Debug}" --no-build --no-restore "$@"
