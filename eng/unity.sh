#!/usr/bin/env bash
set -euo pipefail
project="${SA_PROJECT:-/home/i/ruk2}"
exec 9>"${SA_UNITY_LOCK:-/tmp/sa-unity.lock}"
flock 9
cd "$project"
command=(unity command --caller plugin --skill unity-cli --project-path "$PWD" --result-only)

if ! "${command[@]}" console get --tail 1 >/dev/null 2>&1; then
  echo "Unity Editor is not running or its Pipeline server is unreachable. Run eng/unity_start.sh first." >&2
  exit 3
fi

recompile() {
  "${command[@]}" script recompile >/dev/null
  sleep 4
  local status
  for _ in $(seq 1 100); do
    status=$("${command[@]}" script recompile_status) || status=""
    if grep -Eq '"status"[[:space:]]*:[[:space:]]*"(completed|up_to_date|idle)"' <<<"$status"; then
      python3 -c 'import json,sys
t=sys.stdin.read()
d=json.JSONDecoder().raw_decode(t[t.index("{"):])[0]
print("compile failed:", d.get("failed"))
for error in d.get("errors", [])[:25]:
    print(error)
sys.exit(1 if d.get("failed") or d.get("errors") or d.get("errorCount", 0) else 0)' <<<"$status"
      "${command[@]}" console status | python3 -c 'import json,sys
t=sys.stdin.read()
d=json.JSONDecoder().raw_decode(t[t.index("{"):])[0]
if d.get("groundTruth", {}).get("compilationFailed") or d.get("compilationFailed"):
    sys.exit("Unity Console reports compilation errors")'
      return
    fi
    sleep 3
  done
  echo "Timed out waiting for Unity compilation in $PWD: $status" >&2
  return 1
}

test_assembly() {
  "${command[@]}" console clear >/dev/null 2>&1
  "${command[@]}" --timeout 540 test run --mode EditMode --filter "$1" --filter_type assembly "${@:2}" | python3 -c '
import json,sys
t=sys.stdin.read(); d=json.JSONDecoder().raw_decode(t[t.index("{"):])[0]
print(d["Summary"])
failed=[r for r in d["Results"] if r["Status"]!="Passed"]
for r in failed: print("FAIL", r["FullName"], "::", (r["Message"] or "")[:2500].replace("\n"," "))
sys.exit(1 if failed or d["Summary"]["Total"]==0 else 0)'
}

eval_file() {
  "${command[@]}" --timeout 300 script eval_file --file "$1"
}

case "${1:-}" in
  compile) recompile ;;
  test) test_assembly "${2:?assembly name, e.g. SA.Tests}" "${@:3}" ;;
  eval) eval_file "${2:?path to a .cs file whose last statement returns a string}" ;;
  *) echo "usage: eng/unity.sh compile | test <assembly> [--include_explicit true] | eval <file.cs>" >&2; exit 2 ;;
esac
