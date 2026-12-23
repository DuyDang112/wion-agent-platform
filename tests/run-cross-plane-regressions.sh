#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."

export WION_TEST_E2E=true
export WION_TEST_INITIALIZE=false
exec bash tests/with-infrastructure.sh temporal \
  dotnet test tests/WionAgent.Execution.E2E.Tests -c "${CONFIGURATION:-Debug}" --no-build --no-restore --logger 'console;verbosity=normal' "$@"
