#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)
tests_dir="$root/src/ExecutionPlane/tests"
configuration=${CONFIGURATION:-Debug}

cd "$root"
if [[ $# -eq 0 ]]; then
  dotnet test "$tests_dir/WionAgent.Runtime.UnitTests" -c "$configuration" --no-build --no-restore
fi

export WION_TEST_E2E=true WION_TEST_INITIALIZE=false
exec bash tests/with-infrastructure.sh temporal \
  dotnet test "$tests_dir/WionAgent.Execution.IntegrationTests" -c "$configuration" \
  --no-build --no-restore --logger 'console;verbosity=normal' "$@"
