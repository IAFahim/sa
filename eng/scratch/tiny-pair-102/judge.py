"""Read-only exact three-arm SA #102 focused result judge."""
from pathlib import Path
from collections import Counter
import hashlib
import json
import os
import re
import stat
import sys
import uuid
import xml.etree.ElementTree as ET

ROLES = ("e497", "e648", "c4cf")
TFMS = ("net10.0", "netstandard2.1")
PRODUCTS = {"SA.Animation", "SA.Motion", "SA.Shape", "SA.Animation.Content"}
CASE_SHA = "f7e7e9f3cbcdbcba62f85f3982f39151c45a1b395010bc9ee3dae6747f33c948"
ACTUAL_ID_SHA = "49e07eb3645b1d3b816e9b1e43cbbe9adcc93b4063b767f09229bd9582d5728b"
BASE = "4b22df37a046ca8abecf12788a52d30bfc6bb1c4"
FILTER = "FullyQualifiedName~SA.Animation.Tests.MotionWarpSmallCapTests|FullyQualifiedName~SA.Animation.Tests.TinyWideMotionWarpCompositionTests|FullyQualifiedName~SA.Animation.Tests.TinyFiniteMotionWarpExactCapEqualityTests"
FIXTURES = {
    "MotionWarpSmallCapTests": "ec09535e34f0eb98794aafc17d410e96a165db8ea0a69d914fa0f08221ff4ad3",
    "TinyWideMotionWarpCompositionTests": "d99acd217c1fce40340c8872ba0e6efecae1158b5f781ed4418719370e5343ea",
    "TinyFiniteMotionWarpExactCapEqualityTests": "ffcaf889bf9b4bfc614dc36fce8df9c42caba9baa4c4157b3b2448025606744c",
}
MOTION = {
    "e497": "72bb0462509ac1327acfedf78c8004d4b86ff310d8e798fc26f65dbb349798c0",
    "e648": "878d0b2cb4bea803ba72433c13d1548395b5fa932ac226b4ae7f0390c9c57bb4",
    "c4cf": "e6b9346f929d49304231304ed08f8e24b36074ab445fdd6390bf1b93c741e4a6",
}
EXPECTED = {
    "e497": dict(passed=107, failed=8, skip=0, exit=1),
    "e648": dict(passed=115, failed=0, skip=0, exit=0),
    "c4cf": dict(passed=115, failed=0, skip=0, exit=0),
}
MESSAGE = "The exact stored change exceeds the strict positive cap."
SDK = "10.0.405"
RUNTIME = "10.0.16"
NS = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
ADAPTER = "executor://xunit/VsTestRunner3/netcore/"
LIST = "8c84fa94-04c1-424b-9868-57a2d4851a1d"
ALL_LIST = "19431567-8539-422a-85d7-44ee4e166bda"
TYPE = "13cdc9d9-ddb5-4fa4-a97d-d965ccfc6d4b"
SHA_RE = re.compile(r"[0-9a-f]{64}")
MARKER = re.compile(r"\[xUnit\.net [0-9:.]+\]\s+(.+) \[FAIL\]")

def require(ok, reason):
    if not ok:
        raise RuntimeError(reason)

def sha(data):
    return hashlib.sha256(data).hexdigest()

def issha(value):
    return isinstance(value, str) and SHA_RE.fullmatch(value) is not None

def stamp(path):
    st = path.lstat()
    require(stat.S_ISREG(st.st_mode) and not path.is_symlink(), "not a regular file: "+str(path))
    return (st.st_dev, st.st_ino, st.st_mode, st.st_size, st.st_mtime_ns, st.st_ctime_ns)

def canonical(path):
    require(path.is_absolute() and path.resolve(strict=True)==path, "not canonical: "+str(path))
    return path

def directory(path):
    require(canonical(path).is_dir() and not path.is_symlink(), "not a directory: "+str(path))
    return path

def read(path, limit=5_000_000):
    canonical(path)
    before=stamp(path)
    require(0 < before[3] <= limit, "invalid receipt size: "+str(path))
    raw=path.read_bytes()
    require(len(raw)==before[3] and stamp(path)==before, "file changed: "+str(path))
    return raw, before

def digest(path):
    canonical(path)
    before=stamp(path)
    with path.open("rb") as stream:
        code=hashlib.file_digest(stream,"sha256").hexdigest()
    require(stamp(path)==before, "file changed: "+str(path))
    return code,before

def no_duplicates(pairs):
    out={}
    for k,v in pairs:
        require(k not in out, "duplicate JSON key: "+str(k))
        out[k]=v
    return out

def decode_json(raw):
    return json.loads(raw,object_pairs_hook=no_duplicates)

def decode_text(raw):
    return raw.decode("utf-8-sig",errors="strict").replace("\r\n","\n")

def guid(value):
    require(isinstance(value,str) and uuid.UUID(value).int!=0 and str(uuid.UUID(value))==value,
            "invalid GUID")
    return value

def tags(node):
    return [q.tag for q in node]

def exact_children(node, names):
    require(node is not None and tags(node)==[NS+x for x in names], "unexpected XML children")

def fqn(name):
    return name.split("(",1)[0]

def load_cases(raw):
    require(sha(raw)==CASE_SHA, "case manifest SHA")
    obj=decode_json(raw)
    require(obj["format"]==1 and obj["baseCommit"]==BASE and obj["filter"]==FILTER
            and obj["perTarget"]==EXPECTED, "wrong case manifest contract")
    rows=obj["cases"]
    cases={q["display"]:q for q in rows}
    require(len(rows)==len(cases)==115, "case manifest cardinality")
    require(Counter(q["group"] for q in rows)=={"tiny49":49,"overlap":54,"strict12":12},
            "case manifest groups")
    require(Counter(q["class"] for q in rows)=={
        "MotionWarpSmallCapTests":49,"TinyWideMotionWarpCompositionTests":54,
        "TinyFiniteMotionWarpExactCapEqualityTests":12}, "case manifest classes")
    known=[]
    for name,q in cases.items():
        require(fqn(name).startswith("SA.Animation.Tests."+q["class"]+".")
                and q["class"] in FIXTURES, "case FQN")
        require(set(q["expect"])==set(ROLES) and q["expect"]["e648"]==q["expect"]["c4cf"]=="Passed",
                "unexpected candidate outcome")
        if q["group"]=="tiny49":
            known.append(guid(q["id"]))
        else:
            require(q["id"] is None, "new ID must be learned")
        if q["expect"]["e497"]=="Failed":
            err=q["expectedFailure"]
            method=fqn(name).rsplit(".",1)[1]
            line=95 if method=="AdvancingTinyFiniteCapNeedsNearBelowAndNormLossChecks" else 152
            require(q["group"]=="strict12" and method in (
                "AdvancingTinyFiniteCapNeedsNearBelowAndNormLossChecks",
                "AdvancingTinyFiniteCapChecksExactAppliedNormAtRoundedEquality")
                and err=={"assertion":MESSAGE,"sourceLine":line,
                          "sourcePath":"tests/SA.Animation.Tests/TinyFiniteMotionWarpExactCapEqualityTests.cs"},
                "wrong intended failure")
        else:
            require(q["expect"]["e497"]=="Passed" and "expectedFailure" not in q, "wrong control")
    require(len(known)==len(set(known))==49 and sum(q["expect"]["e497"]=="Failed" for q in rows)==8,
            "baseline oracle cardinality")
    return cases

def failure_stack(name,case,stack):
    src=case["expectedFailure"]
    first=stack.splitlines()[0].strip() if stack.splitlines() else ""
    m=fqn(name)
    args=("Boolean negative, Boolean oneUlpBelow" if src["sourceLine"]==95
          else "Boolean negative, Boolean threeAxes, Boolean hiddenTail")
    expected="at "+m+"("+args+") in /_/"+src["sourcePath"]+":line "+str(src["sourceLine"])
    require(first==expected, "wrong strict failure site: "+name+" / "+first[:240])

def verify_trx(raw,cases,role,host,seen):
    require(0<len(raw)<5_000_000 and b"<!DOCTYPE" not in raw.upper() and b"<!ENTITY" not in raw.upper(),
            "unsafe TRX framing")
    e=ET.fromstring(raw)
    require(e.tag==NS+"TestRun" and all(v.tag.startswith(NS) for v in e.iter()), "TRX namespace")
    exact_children(e,"Times TestSettings Results TestDefinitions TestEntries TestLists ResultSummary".split())
    results_node=e.find(NS+"Results")
    defs_node=e.find(NS+"TestDefinitions")
    entries_node=e.find(NS+"TestEntries")
    lists_node=e.find(NS+"TestLists")
    n=len(cases)
    exact_children(results_node,["UnitTestResult"]*n)
    exact_children(defs_node,["UnitTest"]*n)
    exact_children(entries_node,["TestEntry"]*n)
    exact_children(lists_node,["TestList","TestList"])
    require({q.get("id"):q.get("name") for q in lists_node}=={
        LIST:"Results Not in a List",ALL_LIST:"All Loaded Results"}, "test lists")
    ids={}
    executions={}
    fail=[]
    for r in results_node:
        name=r.get("testName")
        require(name in cases and name not in ids, "unexpected or duplicate case: "+str(name))
        case=cases[name]
        test=guid(r.get("testId"))
        execution=guid(r.get("executionId"))
        require(test not in executions and execution not in executions.values(), "duplicate identity")
        require(case["id"] is None or test==case["id"], "historical 49-case ID drift: "+name)
        require(r.get("testType")==TYPE and r.get("testListId")==LIST
                and r.get("relativeResultsDirectory")==execution, "result identity metadata")
        require(r.get("outcome")==case["expect"][role], "unexpected outcome: "+name)
        ids[name]=test
        executions[test]=execution
        if r.get("outcome")=="Failed":
            fail.append(name)
            exact_children(r,["Output"])
            exact_children(r.find(NS+"Output"),["ErrorInfo"])
            error=r.find("./"+NS+"Output/"+NS+"ErrorInfo")
            exact_children(error,["Message","StackTrace"])
            exact_children(error.find(NS+"Message"),[])
            exact_children(error.find(NS+"StackTrace"),[])
            require(error.findtext(NS+"Message")==case["expectedFailure"]["assertion"],
                    "wrong strict failure message: "+name)
            failure_stack(name,case,error.findtext(NS+"StackTrace",""))
        else:
            require(r.get("outcome")=="Passed", "nonpassing control")
            exact_children(r,[])
    require(set(ids)==set(cases) and len(set(ids.values()))==n, "incorrect result set")
    run=guid(e.get("id"))
    fresh={run,*executions.values()}
    require(len(fresh)==n+1 and not fresh.intersection(seen)
            and not fresh.intersection(executions.keys()), "reused run or execution")
    expect=set(fail)
    require(expect=={k for k,q in cases.items() if q["expect"][role]=="Failed"},
            "incorrect failures")
    require(len(entries_node)==n and {q.get("testId"):q.get("executionId") for q in entries_node}==executions
            and all(q.get("testListId")==LIST and not list(q) for q in entries_node), "entry identity mismatch")
    dmap={}
    dnames=set()
    path=str(host/"SA.Animation.Tests.dll")
    for q in defs_node:
        exact_children(q,["Execution","TestMethod"])
        key=q.get("id")
        name=q.get("name")
        require(key not in dmap and name not in dnames and ids.get(name)==key, "definition identity")
        dnames.add(name)
        dmap[key]=q.find(NS+"Execution").get("id")
        m=q.find(NS+"TestMethod")
        exact_children(q.find(NS+"Execution"),[])
        exact_children(m,[])
        loaded=m.get("codeBase","").replace("\\","/")
        require(loaded==path and q.get("storage","").replace("\\","/")==loaded.lower()
                and m.get("adapterTypeName")==ADAPTER and fqn(name)==m.get("className","")+"."+m.get("name",""),
                "wrong definition codeBase/class: "+str(name))
    require(dmap==executions and dnames==set(ids),"definition execution mismatch")
    summary=e.find(NS+"ResultSummary")
    require(summary.get("outcome")==("Failed" if expect else "Completed"),"run outcome")
    exact_children(summary,["Counters","Output"]+(["RunInfos"] if expect else []))
    out=summary.find(NS+"Output")
    exact_children(out,["StdOut"])
    exact_children(out.find(NS+"StdOut"),[])
    stdout=out.findtext(NS+"StdOut","")
    header=r"^\[xUnit\.net [0-9:.]+\] xUnit\.net VSTest Adapter v3\.1\.5\+1b188a7b0a \(64-bit \.NET "+re.escape(RUNTIME)+r"\)$"
    require(len(re.findall(header,stdout,re.M))==1,"adapter/runtime header")
    for word,spaces in (("Discovering:",r"\s+"),("Discovered:",r"\s+"),("Starting:",r"\s+"),("Finished:",r"\s+")):
        pat=r"^\[xUnit\.net [0-9:.]+\]"+spaces+re.escape(word)+r"\s+SA\.Animation\.Tests$"
        require(len(re.findall(pat,stdout,re.M))==1,"missing or duplicate xUnit lifecycle: "+word)
    require(re.search(r"\[xUnit\.net [0-9:.]+\]\s+Finished:\s+SA\.Animation\.Tests\s*$",stdout)
            and not re.search(r"\[(?:WARN|ERROR|SKIP|FAIL)\]",stdout),"unexpected suite stdout")
    require(stdout.count("Stack Trace:")==len(expect) and stdout.count(MESSAGE)==len(expect),
            "wrong summary assertion census")
    counter=summary.find(NS+"Counters")
    zero="error timeout aborted inconclusive passedButRunAborted notRunnable notExecuted disconnected warning completed inProgress pending".split()
    counts={"total":str(n),"executed":str(n),"passed":str(n-len(expect)),"failed":str(len(expect))}
    counts.update({k:"0" for k in zero})
    require(counter.attrib==counts,"unexpected TRX counters")
    if expect:
        infos=summary.find(NS+"RunInfos")
        exact_children(infos,["RunInfo"]*len(expect))
        names=[]
        for info in infos:
            exact_children(info,["Text"])
            exact_children(info.find(NS+"Text"),[])
            require(info.get("outcome")=="Error","unexpected RunInfo result")
            m=MARKER.fullmatch(info.findtext(NS+"Text",""))
            require(m is not None,"unrecognized run diagnostic")
            names.append(m.group(1))
        require(Counter(names)==Counter(expect),"missing, duplicate or extra failure marker")
    seen.update(fresh)
    return ids,sorted(expect),run,sorted(fresh)

def verify_log(text,report,host,expect,passed):
    require(len(re.findall(r"^VSTest version 18\.7\.0 \(x64\)$",text,re.M))==1,"console VSTest")
    require(len(re.findall(r"^A total of 1 test files matched the specified pattern\.$",text,re.M))==1,
            "wrong console test-file count")
    selected=re.findall(r"^Test run for (.+)$",text,re.M)
    require(not selected or selected==[str(host/"SA.Animation.Tests.dll")+" (.NETCoreApp,Version=v10.0)"],
            "console test assembly")
    require(re.findall(r"^Results File: (.+)$",text,re.M)==[str(report)],"console result file")
    final=re.findall(r"^(Passed!|Failed!)\s*-\s*Failed:\s*(\d+),\s*Passed:\s*(\d+),\s*Skipped:\s*(\d+),\s*Total:\s*(\d+),\s*Duration:\s*[^\r\n]+ - SA\.Animation\.Tests\.dll \(net10\.0\)$",text,re.M)
    require(len(re.findall(r"^(?:Passed!|Failed!)",text,re.M))==1
            and final==[("Failed!" if expect else "Passed!",str(len(expect)),str(passed),"0","115")],
            "console summary")
    markers=[m.group(1) for line in text.splitlines() if (m:=MARKER.fullmatch(line))]
    failed=re.findall(r"^  Failed (.+) \[[^\]\r\n]+\]$",text,re.M)
    require(Counter(markers)==Counter(expect) and Counter(failed)==Counter(expect),
            "console failure names")
    require(text.count(MESSAGE)==len(expect) and len(re.findall(r"^  Error Message:$",text,re.M))==len(expect),
            "console assertion count")
    require(not re.search(r"\[(?:WARN|ERROR|SKIP)\]|(?mi:^\s*(?:warning:|error:|testhost process|the active test run was aborted))",text),
            "unexpected console diagnostic")

def source_seal(source,role):
    paths={source/"tests/SA.Animation.Tests"/(name+".cs"):digest(source/"tests/SA.Animation.Tests"/(name+".cs"))[0]
           for name in FIXTURES}
    require(all(paths[source/"tests/SA.Animation.Tests"/(name+".cs")]==code for name,code in FIXTURES.items()),
            "fixture source changed")
    require(digest(source/"src/SA.Animation/Gameplay/MotionWarp.cs")[0]==MOTION[role],
            "canonical MotionWarp source mismatch")
    return paths

def host_seal(host):
    snapshot={}
    for p in host.rglob("*"):
        require(not p.is_symlink(),"host symlink")
        if p.is_dir():
            continue
        require(p.is_file(),"host nonregular")
        snapshot[p.relative_to(host).as_posix()]=digest(p)[0]
    require(snapshot,"empty test image")
    return snapshot

def absent_compile(path):
    require(not path.exists() and not path.is_symlink(),"logical execution root still exists")

def path_identity(path,leaf_file=False):
    canonical(path)
    it=path.lstat()
    require((stat.S_ISREG(it.st_mode) if leaf_file else stat.S_ISDIR(it.st_mode))
            and not path.is_symlink(),"archive carrier type")
    return {"dev":it.st_dev,"ino":it.st_ino,"uid":it.st_uid}

def archive_identity(source,host):
    return {"source":path_identity(source),"host":path_identity(host),
            "assembly":path_identity(host/"SA.Animation.Tests.dll",True)}

def json_hash(value):
    return sha(json.dumps(value,sort_keys=True).encode())

def verify_archive_move(arm,source,host,run_source,run_host,work_id,seen=None):
    move=arm.get("archiveMove")
    require(isinstance(move,dict) and set(move)=={
        "fromSource","toSource","fromHost","toHost","before","after","sourceSHA256","hostDigest",
        "graphDigest","compilerDigest","runtimeTraceDigest","rawTrxSHA256"},"archive move receipt schema")
    require(arm.get("runSource")==str(run_source) and arm.get("runHost")==str(run_host)
            and move["fromSource"]==str(run_source) and move["fromHost"]==str(run_host)
            and move["toSource"]==str(source) and move["toHost"]==str(host),"logical/archived path receipt")
    require(issha(arm.get("sourceSHA256")) and move["sourceSHA256"]==arm["sourceSHA256"]
            and move["hostDigest"]==arm.get("hostDigest") and move["rawTrxSHA256"]==arm.get("trx")
            and move["graphDigest"]==json_hash(arm.get("graphs"))
            and move["compilerDigest"]==json_hash(arm.get("compiler"))
            and move["runtimeTraceDigest"]==json_hash(arm.get("runtimeTrace")),"archive sealed evidence")
    trace=arm.get("runtimeTrace")
    require(isinstance(trace,dict) and trace.get("host")==str(run_host/"testhost.dll")
            and trace.get("deps")==str(run_host/"SA.Animation.Tests.deps.json")
            and trace.get("traceSHA256")==arm.get("hosttraceSHA256"),"logical runtime trace receipt")
    actual=archive_identity(source,host)
    require(move["before"]==move["after"]==actual,"archive rename inode/device/owner mismatch")
    keys=set()
    for side in ("before","after"):
        require(set(move[side])=={"source","host","assembly"},"archive identity census")
        for identity in move[side].values():
            require(set(identity)=={"dev","ino","uid"} and all(type(v) is int for v in identity.values())
                    and identity["dev"]==work_id["dev"] and identity["uid"]==work_id["uid"]
                    and identity["ino"]>0,"archive volume/owner identity")
    for row in actual.values():
        keys.add((row["dev"],row["ino"]))
    require(len(keys)==3,"duplicate source/host/assembly inode")
    if seen is not None:
        require(not keys.intersection(seen),"reused archive inode")
        seen.update(keys)
    return actual

def main():
    require(len(sys.argv)==2,"usage: judge.py OUT")
    out=directory(Path(sys.argv[1]))
    require(out.name=="sa102-proof","wrong output root")
    work=directory(out.parent/"sa102-work")
    work_id=path_identity(work)
    run_source=work/"compile"
    run_host=run_source/"tests/SA.Animation.Tests/bin/Release/net10.0"
    absent_compile(run_source)
    archive_seen=set()
    require({p.name for p in out.glob("*.trx")}=={r+"-"+t+".trx" for r in ROLES for t in TFMS},
            "unexpected primary TRX census")
    case_path=canonical(Path(__file__).resolve().parent/"cases.json")
    cases_bytes,case_stamp=read(case_path)
    cases=load_cases(cases_bytes)
    sdk_path=out/"sdk.json"
    sdk_bytes,sdk_stamp=read(sdk_path)
    sdk=decode_json(sdk_bytes)
    require(sdk.get("sdk")==SDK and sdk.get("runtime")==RUNTIME,"SDK/runtime receipt")
    seen=set()
    observed=None
    receipts={}
    evidence={}
    raw_inodes=set()
    for role in ROLES:
        for tfm in TFMS:
            label=role+"-"+tfm
            arm_path=out/(label+".json")
            trx_path=out/(label+".trx")
            arm_bytes,arm_stamp=read(arm_path)
            trx,txstamp=read(trx_path)
            arm=decode_json(arm_bytes)
            expect=EXPECTED[role]
            source=directory(work/"build"/role/tfm)
            host=directory(source/"tests/SA.Animation.Tests/bin/Release/net10.0")
            require(arm.get("role")==role and arm.get("tfm")==tfm and arm.get("source")==str(source)
                    and arm.get("host")==str(host) and type(arm.get("exit")) is int
                    and arm["exit"]==expect["exit"] and arm.get("runtime")==RUNTIME,
                    "arm receipt identity "+label)
            require(arm.get("trx")==sha(trx) and all(issha(arm.get(k)) for k in
                    ("assembly","hostDigest","stdoutSHA256","hosttraceSHA256")), "arm receipt hash "+label)
            require(isinstance(arm.get("products"),dict) and set(arm["products"])==PRODUCTS
                    and all(issha(v) for v in arm["products"].values())
                    and arm.get("graphs") and arm.get("compiler"),"arm carrier receipt "+label)
            moved=verify_archive_move(arm,source,host,run_source,run_host,work_id,archive_seen)
            raw=directory(work/"raw"/label)
            log_path=raw/"test.log"
            trace_path=raw/"hosttrace.log"
            log,log_stamp=read(log_path,20_000_000)
            trace_sha,trace_stamp=digest(trace_path)
            require(sha(log)==arm["stdoutSHA256"] and trace_sha==arm["hosttraceSHA256"]
                    and trace_stamp[3]>0,"raw local trace/log receipt "+label)
            ids,failure,run,fresh=verify_trx(trx,cases,role,run_host,seen)
            require(len(failure)==expect["failed"],"TRX count "+label)
            verify_log(decode_text(log),trx_path,run_host,failure,expect["passed"])
            require(observed is None or observed==ids,"case identity drift "+label)
            observed=ids
            for p,h,t in ((arm_path,sha(arm_bytes),arm_stamp),(trx_path,sha(trx),txstamp),
                          (log_path,sha(log),log_stamp),(trace_path,trace_sha,trace_stamp)):
                inode=t[:2]
                require(inode not in raw_inodes,"reused raw evidence inode")
                raw_inodes.add(inode)
                evidence[p]=(h,t)
            receipts[label]={"role":role,"tfm":tfm,"source":source,"host":host,"arm":arm,
                             "runId":run,"fresh":fresh,"failures":failure,"moved":moved}
    require(len(receipts)==6 and len(seen)==6*116 and len(observed)==115 and len(archive_seen)==18,"incomplete pair or archive custody")
    require(all(len({receipts[r+"-"+t]["arm"]["products"]["SA.Animation"] for r in ROLES})==3
                for t in TFMS),"product arms not distinct")
    report={}
    for label,item in receipts.items():
        source,host,arm,tfm=item["source"],item["host"],item["arm"],item["tfm"]
        require(verify_archive_move(arm,source,host,run_source,run_host,work_id)==item["moved"],"archive identity before source/host seal")
        source_seal(source,item["role"])
        snap=host_seal(host)
        require(sha(json.dumps(snap,sort_keys=True).encode())==arm["hostDigest"]
                and snap.get("SA.Animation.Tests.dll")==arm["assembly"],"host image seal "+label)
        for name,code in arm["products"].items():
            local=host/(name+".dll")
            require(snap.get(local.name)==code,"host product seal "+label+" "+name)
            blob,_=read(local,50_000_000)
            require(sha(blob)==code,"host product readback "+label+" "+name)
            tags={k for k,v in {"net10.0":b".NETCoreApp,Version=v10.0",
                                "netstandard2.1":b".NETStandard,Version=v2.1"}.items() if v in blob}
            require(tags=={tfm},"host product TFM "+label+" "+name)
        report[label]={"passed":115-len(item["failures"]),"failed":item["failures"],
                       "exit":arm["exit"],"runId":item["runId"],"trx":arm["trx"],
                       "assembly":arm["assembly"],"products":arm["products"],
                       "hostDigest":arm["hostDigest"],"stdoutSHA256":arm["stdoutSHA256"],
                       "hosttraceSHA256":arm["hosttraceSHA256"]}
    for p,old in evidence.items():
        require(digest(p)==old,"final raw receipt drift: "+str(p))
    require(digest(case_path)==(CASE_SHA,case_stamp) and digest(sdk_path)==(sha(sdk_bytes),sdk_stamp),
            "final manifest/SDK drift")
    absent_compile(run_source)
    require(path_identity(work)==work_id,"archive work root changed")
    require(all(verify_archive_move(x["arm"],x["source"],x["host"],run_source,run_host,work_id)==x["moved"]
                for x in receipts.values()),"final archive move identity drift")
    identity=sha(json.dumps(sorted(observed.items()),separators=(",",":")).encode())
    require(identity==ACTUAL_ID_SHA,"full prior actual 115-case identity drift")
    print("SA102_FOCUSED_RESULT_PASS "+json.dumps({"scope":"portable-only-115-focused-per-arm",
          "cases":len(observed),"runs":6,"executions":6*115,"passes":674,"expectedRed":16,
          "identitySHA256":identity,"observedIDs":dict(sorted(observed.items())),"arms":report},sort_keys=True))

if __name__=="__main__":
    try:
        main()
    except Exception as exc:
        print("SA102_FOCUSED_RESULT_HOLD "+str(exc),file=sys.stderr)
        sys.exit(1)
