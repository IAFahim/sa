#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."

for argument in "$@"; do
  case "$argument" in
    --no-unity|--demo) ;;
    *) echo "Usage: scripts/verify-sa.sh [--no-unity] [--demo]" >&2; exit 2 ;;
  esac
done

failures=0
eng/verify.sh "$@" || failures=$((failures + 1))
scripts/verify-inbetween.sh || failures=$((failures + 1))
echo "SA verification: $failures of 2 modules failed"
exit "$failures"
