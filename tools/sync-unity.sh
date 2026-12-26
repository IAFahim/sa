#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
"${SA_VERIFY_PYTHON:-python3}" eng/sync_unity.py "$@"
if [[ -f inbetween/tools/sync-unity.sh ]]; then
  bash inbetween/tools/sync-unity.sh "$@"
fi
