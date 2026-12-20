#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
python3 examples/control-plane/demo.py
