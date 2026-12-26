#!/usr/bin/env bash
set -euo pipefail
project="${SA_PROJECT:-/home/i/ruk2}"
log="${SA_UNITY_LOG:-$PWD/artifacts/unity-editor-current.log}"
reachable() { unity command --caller plugin --skill unity-cli --project-path "$PWD" --result-only console get --tail 1 >/dev/null 2>&1; }
exec 9>"${SA_UNITY_LOCK:-/tmp/sa-unity.lock}"
flock 9
cd "$project"
if reachable; then echo "unity editor already reachable"; exit 0; fi
if [ -e Temp/UnityLockfile ] || [ -e Temp/UnityLockFile ]; then
  echo "Unity holds the project lock at $PWD. Waiting for the existing Editor."
else
  editor="${SA_UNITY_EDITOR:-}"
  if [[ ! -f "$editor" || ! -x "$editor" ]]; then
    echo "Set SA_UNITY_EDITOR to the executable path of your installed Unity Editor." >&2
    exit 1
  fi
  mkdir -p "$(dirname "$log")"
  flags=(-projectpath "$PWD" -logFile "$log")
  if [ "${SA_UNITY_WINDOW:-0}" != "1" ]; then flags+=(-batchmode); fi
  setsid nohup "$editor" "${flags[@]}" 9>&- >/dev/null 2>&1 &
fi
for _ in $(seq 1 120); do
  if reachable; then echo "unity editor reachable"; exit 0; fi
  sleep 5
done
echo "unity editor did not become reachable within 10 minutes; see $log" >&2
exit 1
