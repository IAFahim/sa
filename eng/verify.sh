#!/usr/bin/env bash
set -uo pipefail
cd "$(dirname "$0")/.."
python="${SA_VERIFY_PYTHON:-python3}"
unity=1
demo=0
for argument in "$@"; do
  [ "$argument" = "--no-unity" ] && unity=0
  [ "$argument" = "--demo" ] && demo=1
done
mkdir -p artifacts/verify
failures=0
rows=()

step() {
  local name="$1"; shift
  local started=$SECONDS
  if "$@" >"artifacts/verify/$name.log" 2>&1; then status=pass; else status=FAIL; failures=$((failures + 1)); fi
  rows+=("$name|$status|$((SECONDS - started))")
  printf '%-30s %-5s %4ss\n' "$name" "$status" "$((SECONDS - started))"
  if [ "$status" = FAIL ]; then
    grep -E -A 20 '^[[:space:]]*Failed [^!]|error [A-Z]+[0-9]+|Test Run Aborted|exited with error|Unhandled exception' "artifacts/verify/$name.log" | head -n 200 || true
    echo "--- last 40 lines of artifacts/verify/$name.log"
    tail -n 40 "artifacts/verify/$name.log"
  fi
}

step unity-source-sync bash tools/sync-unity.sh --check
step unity-source-regression "$python" tests/test_unity_sync.py
step unity-wrapper-regression "$python" tests/test_unity_wrapper.py
step demo-wrapper-regression "$python" tests/test_demo_check.py
step layers-dependencies "$python" tests/test_layers_dependencies.py
step bridge-artifact-consistent "$python" eng/check_artifact.py
step source-rules "$python" eng/check_source_rules.py
step source-rules-regression "$python" tests/test_source_rules.py
for project in tests/*/*.csproj; do
  case "$project" in *PackageSmoke*|*Benchmarks*) continue ;; esac
  step "dotnet-$(basename "$(dirname "$project")")" eng/dotnet_test.sh "$project"
done
for project in tests/*Benchmarks*/*.csproj tools/*/*.csproj; do
  step "build-$(basename "$(dirname "$project")")" eng/dotnet_build.sh "$project"
done

step bridge-pack "$python" eng/pack_bridge.py
step humanoid-pack "$python" eng/pack_humanoid.py
step balance-pack "$python" eng/pack_balance.py
step packed-source-consistent "$python" eng/check_artifact.py

if [ "$unity" = 1 ]; then
  step unity-start eng/unity_start.sh
  step unity-compile eng/unity.sh compile
  while read -r assembly; do
    [ -z "$assembly" ] && continue
    step "unity-$assembly" eng/unity.sh test "$assembly"
  done < eng/unity-test-assemblies.txt
fi

if [ "$unity" = 1 ] && [ "$demo" = 1 ]; then
  step reactions-demo "$python" eng/demo_check.py
fi

"$python" - "$failures" "${rows[@]}" <<'PY'
import json, subprocess, sys, time
failures, rows = int(sys.argv[1]), sys.argv[2:]
report = {
    "commit": subprocess.run(["git", "rev-parse", "HEAD"], capture_output=True, text=True).stdout.strip(),
    "dirty": bool(subprocess.run(["git", "status", "--porcelain"], capture_output=True, text=True).stdout.strip()),
    "time": time.strftime("%Y-%m-%dT%H:%M:%S%z"),
    "failures": failures,
    "steps": [dict(zip(("name", "status", "seconds"), row.split("|"))) for row in rows],
}
open("artifacts/verify/report.json", "w").write(json.dumps(report, indent=2) + "\n")
PY
echo "failures: $failures (logs and report.json in artifacts/verify)"
exit $((failures > 0))
