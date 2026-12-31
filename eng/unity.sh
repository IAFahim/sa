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
  "${command[@]}" --timeout 540 test run --mode EditMode --filter "$1" --filter-type assembly "${@:2}" | python3 -c '
import json,math,re,sys
def invalid(reason):
    sys.exit("Invalid Unity test result: " + reason)
def unique_members(pairs):
    obj={}
    for key,value in pairs:
        if key in obj:
            invalid("duplicate JSON member")
        obj[key]=value
    return obj
t=sys.stdin.read()
label=re.compile(r"\[(?:info|warn|warning|debug|trace|error)\](?=[ \t\r\n:]|$)",re.IGNORECASE)
result_label=re.compile(r"CLI[ \t]+result[ \t]*:",re.IGNORECASE)
hint_label=re.compile(r"CLI[ \t]+hint[ \t]*:",re.IGNORECASE)
def body(line):
    line=line.lstrip()
    tag=label.match(line)
    return line[tag.end():].lstrip(" \t:") if tag else line
start=next((m.start() for m in re.finditer(r"[\[{]",t) if not label.match(t,m.start())),None)
if start is None:
    invalid("no JSON object or array")
announced=False
for raw in t[:start].splitlines():
    line=body(raw)
    marker=result_label.match(line)
    if marker:
        announced=True
        if line[marker.end():].strip():
            invalid("malformed result before JSON")
    elif announced and line.strip() and not hint_label.match(line) and not label.match(raw.lstrip()):
        invalid("malformed result before JSON")
try:
    d,end=json.JSONDecoder(parse_constant=lambda _: invalid("nonfinite JSON number"),object_pairs_hook=unique_members).raw_decode(t[start:])
except json.JSONDecodeError:
    invalid("malformed JSON")
tail=t[start+end:]
for line in tail.splitlines():
    line=body(line)
    if result_label.match(line) or line.startswith(("{","[")):
        invalid("additional structured result")
# A textual hint can precede a second frame on the same line. Decode actual
# structures anywhere, but do not treat ordinary option/name/number hints as frames.
decoder=json.JSONDecoder()
json_prefix=re.compile(r"\{\s*\"|\[\s*\{")
decoded_until=0
for match in re.finditer(r"[\[{]",tail):
    at=match.start()
    if at<decoded_until:
        continue
    try:
        extra,decoded_until=decoder.raw_decode(tail,at)
    except json.JSONDecodeError:
        if json_prefix.match(tail,at):
            invalid("malformed additional structured result")
        continue
    # Examine nested decoded containers, not bracket characters inside JSON strings.
    pending=[extra]
    while pending:
        extra=pending.pop()
        if isinstance(extra,dict):
            if "Summary" in extra or "Results" in extra:
                invalid("additional structured result")
            pending.extend(extra.values())
        elif isinstance(extra,list):
            if any(isinstance(row,dict) for row in extra):
                invalid("additional structured result")
            pending.extend(extra)
array=isinstance(d,list)
if array:
    results=d
    name_key,status_key,message_key="fullName","status","message"
elif isinstance(d,dict):
    summary,results=d.get("Summary"),d.get("Results")
    if not isinstance(summary,dict) or not isinstance(results,list) or type(summary.get("Total")) is not int or summary["Total"]!=len(results):
        invalid("inconsistent Summary/Results")
    name_key,status_key,message_key="FullName","Status","Message"
else:
    invalid("expected an object or array")
rows=[]
for r in results:
    if not isinstance(r,dict):
        invalid("test row must be an object")
    name,status,message=r.get(name_key),r.get(status_key),r.get(message_key)
    if not isinstance(name,str) or not name.strip() or not isinstance(status,str) or not status.strip() or message_key not in r or message is not None and not isinstance(message,str):
        invalid("missing or invalid test row fields")
    if array:
        duration=r.get("duration")
        if type(duration) not in (int,float) or duration<0 or isinstance(duration,float) and not math.isfinite(duration) or "stackTrace" not in r:
            invalid("missing or invalid list row fields")
        if status=="Passed" and (message is not None or r["stackTrace"] is not None):
            invalid("passing row has a diagnostic")
    rows.append((name,status,message))
failed=[r for r in rows if r[1]!="Passed"]
passed=len(rows)-len(failed)
skipped=sum(r[1]=="Skipped" for r in rows)
failed_status=sum(r[1]=="Failed" for r in rows)
if array:
    summary={"Total":len(rows),"Passed":passed,"Skipped":skipped,"Failed":failed_status,
             "OtherNonPassed":len(failed)-skipped-failed_status,"NonPassed":len(failed)}
else:
    for key,count in (("Passed",passed),("Skipped",skipped),("Failed",failed_status)):
        if key in summary and (type(summary[key]) is not int or summary[key]!=count):
            invalid("inconsistent Summary status counts")
print(summary)
for name,status,message in failed:
    detail=(message or "")[:2500].replace("\n"," ")
    if array: detail+=" [status="+status+"]"
    print("SKIP" if array and status=="Skipped" else "FAIL",name,"::",detail)
sys.exit(1 if failed or not rows else 0)'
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
