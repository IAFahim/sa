#!/usr/bin/env python3
"""Read four completed SA94 scratch receipts. No editor/benchmark launch."""
import base64, binascii, hashlib, json, math, re, statistics, sys
from pathlib import Path

SLOTS = ("A1-stock", "B1-candidate", "B2-candidate", "A2-stock")
NAMES = ("ordinary8", "mixed17", "upper", "lower", "neutral", "sum-overflow", "exp-overflow")
COMMON = set(NAMES[:2])
SHA = {"stock": "900f942295a9b4ad7df53fa0303c3816cf7c0c1e1be33d47cb26e347a30c42a3",
       "candidate": "56fbcaa3e1ce44efa6b40f962aaf1f960a1ba084af1825e5ce6eb172d72d0038"}
REFS = {"stock": ("d456f4da54c435f6959d3eb37a80d7f440fa92c3", "dea7bb9de68b3c9c2b24b27f8da08ffee74b7b09"),
        "candidate": ("81960308e849e536cde60badc4e34ef20feed7a5", "64fb757a8284ab5f258a238ad72bb0897d416ff7")}
ARTIFACT = {"stock": "0a044ea35047173dfa0d684cca6840660230eabdb1e2d4ba0ceb271f25d3288b",
            "candidate": "edee89be7912c8c3b7ceb9613c33e1dbae4cd86f368042ca4bb5329df489db98"}
MATH_SHA = {"stock": "4329526fecabde6f401a4ca848aaaa94c8175281bdce20c8027decc9981877b7",
            "candidate": "72855e694bfcc5eec06e5f388211dcd62ee9a05338b04de7ac24d14462cc846a"}
PERMANENT = "tests/SA.Shape.Tests/ShapeIdentityDeformationTests.cs"
PERMANENT_SHA = "5ae2756699538499a0d8a6aaf8746b318649bdb7089d89e8d76684882dd5d6b6"
PARENT = "af5c460ff5d19ef663867cfd6dc3b6d58a87aebe"
PARENT_DELTA = (
    ":100644 100644 596615d9a0bd160643cf7417ad999926b370a81e 6c25be7ca77d98474bb354a9ac82dfb625408b98 M\tpackages/com.sa.motion.unity/SA.Shape/ShapeMath.cs\n"
    ":100644 100644 81d65b18749b2091b033eb79558b0c53f9693201 f0fe06096c178df398fa7c8d8536bde2c0716c90 M\tpackages/com.sa.motion.unity/SA.Shape/ShapeRig.cs\n"
    ":100644 100644 39c0a0ddfa38f1c0a9b86d7a99535a2a7a00f05b 9fb8cafb97d778e07779ecaae4ba2fa74c19264c M\tpackages/com.sa.motion.unity/artifact.json\n"
    ":100644 100644 596615d9a0bd160643cf7417ad999926b370a81e 6c25be7ca77d98474bb354a9ac82dfb625408b98 M\tsrc/SA.Shape/ShapeMath.cs\n"
    ":100644 100644 81d65b18749b2091b033eb79558b0c53f9693201 f0fe06096c178df398fa7c8d8536bde2c0716c90 M\tsrc/SA.Shape/ShapeRig.cs\n"
    ":000000 100644 0000000000000000000000000000000000000000 f59978c3f0cc41ffe96e69d39c81924182c469fa A\ttests/SA.Shape.Tests/ShapeIdentityDeformationTests.cs\n"
)
PARENT_RECEIPT = (REFS["candidate"][0]+" "+PARENT+"\n"+PARENT_DELTA).encode("ascii")
PARENT_PHASES = ("before", "after", "closed")
FIXTURE = {"MatchedShapeCostTests.cs": "9e963c46c2962e72c32a54f33de520d5518ed4a2808f21964734dc1dff105fd8",
           "SA94.CostProbe.Tests.asmdef": "aa6b071e01143028ae34a4bf8696e145fa9f6e2cb01c8c96f140f6702e55943a"}
VERSIONS = {"com.sa.motion.unity":"0.1.4", "com.sa.unity":"0.4.2",
            "com.unity.entities":"7.0.0", "com.unity.entities.graphics":"7.0.0",
            "com.unity.collections":"7.0.0", "com.unity.burst":"2.0.0", "com.unity.test-framework":"1.9.0",
            "com.unity.render-pipelines.universal":"17.7.0", "com.unity.nuget.newtonsoft-json":"3.2.2"}
TEST = "SA94.CostProbe.MatchedShapeCostTests.MeasureExactShapeKernel"
# Corresponding actual .NET10/NS2.1 managed companion full-float vector SHA, same formulas.
MANAGED_BITS = {
    "ordinary8":"8e546b8e03b93aebe122dd9ba5537a959e6120e5f162d42b1346aefbe2025dc9",
    "mixed17":"189263dac2ff67c513260e97eed6440b813a3a6f76c6a329b09c969f7944721d",
    "upper":"f13d8d2f637404d011d8c3a365a183c820abbbe69c0c7a3eb546d22bd37d1336",
    "lower":"e44b3615c310d9912923cd6ec35974d595bb46737736b806a07536b1d1d8c861",
    "neutral":"61f2e4dff627bc5c60204d3bd4c8d3126bc4b260aaa85fcc83e55d1c7b92d2d6",
    "sum-overflow":"61f2e4dff627bc5c60204d3bd4c8d3126bc4b260aaa85fcc83e55d1c7b92d2d6",
    "exp-overflow":"61f2e4dff627bc5c60204d3bd4c8d3126bc4b260aaa85fcc83e55d1c7b92d2d6"
}

def require(ok, msg):
    if not ok: raise ValueError(msg)

def sha(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()

def obj(p):
    return json.loads(p.read_text(encoding="utf-8"))

def pinned(p, expected):
    require(p.is_file() and not p.is_symlink() and sha(p)==expected, f"archived literal mismatch: {p.name}")

def load(root, slot):
    p = root / slot
    stock = slot.endswith("stock")
    arm = "stock" if stock else "candidate"
    measured = COMMON if stock else set(NAMES)
    require(p.is_dir() and not p.is_symlink(), f"{slot}: archive missing or aliased")
    for directory in (p/"source", p/"project"):
        require(directory.is_dir() and not directory.is_symlink(), f"{slot}: archived source/project missing or aliased")
    label=p/"slot.txt"
    require(label.is_file() and not label.is_symlink() and label.read_bytes()==slot.encode("ascii"), f"{slot}: slot label mismatch")
    identity=p/"source.identity.txt"
    ref,tree=REFS[arm]
    require(identity.is_file() and not identity.is_symlink()
            and identity.read_bytes()==f"commit={ref}\ntree={tree}\n".encode("ascii"), f"{slot}: source identity mismatch")
    for path in ("src/SA.Shape/ShapeRig.cs", "packages/com.sa.motion.unity/SA.Shape/ShapeRig.cs"):
        pinned(p/"source"/path, SHA[arm])
    for path in ("src/SA.Shape/ShapeMath.cs", "packages/com.sa.motion.unity/SA.Shape/ShapeMath.cs"):
        pinned(p/"source"/path, MATH_SHA[arm])
    artifact=p/"source"/"packages/com.sa.motion.unity/artifact.json"
    pinned(artifact,ARTIFACT[arm])
    permanent=p/"source"/PERMANENT
    parent_proof={}
    if stock:
        require(not permanent.exists() and not permanent.is_symlink(),f"{slot}: stock contains candidate permanent tests")
    else:
        pinned(permanent,PERMANENT_SHA)
    for phase in PARENT_PHASES:
        receipt=p/("source-parent."+phase+".txt")
        if stock:
            require(not receipt.exists() and not receipt.is_symlink(),f"{slot}: unexpected candidate parent receipt")
        else:
            require(receipt.is_file() and not receipt.is_symlink() and receipt.read_bytes()==PARENT_RECEIPT,
                    f"{slot}: effective parent delta mismatch ({phase})")
            parent_proof[phase]=sha(receipt)
    for name,digest in FIXTURE.items():
        pinned(p/"project"/"Assets"/"SA94CostProbe"/"Editor"/name,digest)
    initial={"projectBefore":p/"project-inputs.before.sha256", "manifestBefore":p/"manifest.before.json",
             "lockBefore":p/"packages-lock.before.json"}
    require(all(f.is_file() and not f.is_symlink() and f.stat().st_size>0 for f in initial.values()),f"{slot}: fresh skeleton receipts absent")
    cli = obj(p/"test.json")
    # Exact observed Pipeline 1.2.0 --result-only array schema, owner Studio #193 comment 8251508997.
    require(isinstance(cli,list) and len(cli)==1 and isinstance(cli[0],dict), f"{slot}: expected one exact Pipeline result")
    row=cli[0]
    require(set(row)=={"fullName","status","duration","message","stackTrace"}, f"{slot}: unobserved result schema")
    require(row["fullName"]==TEST and row["status"]=="Passed" and row["message"] is None and row["stackTrace"] is None,
            f"{slot}: no exact passing test")
    duration=row["duration"]
    require(type(duration) in (int,float) and math.isfinite(duration) and duration>=0,f"{slot}: invalid actual duration")
    lines = (p/"shape-cost.txt").read_text(encoding="utf-8").splitlines()
    exactly = lambda tag: [s for s in lines if s.startswith(tag)]
    header = exactly("HEADER ")
    require(len(header)==1 and header[0].startswith(f"HEADER slot={slot} source={SHA[arm]} unity=7000.0.0b2 runtime=")
            and header[0].endswith(" arch=X64"),f"{slot}: source/host mismatch")
    active=root/"active"
    path_sha=lambda p: hashlib.sha256(str(p).encode("utf-8")).hexdigest()
    path_line=f"PATH root={path_sha(active)} project={path_sha(active/'project')} source={path_sha(active/'source')}"
    require(exactly("PATH ")==[path_line],f"{slot}: stable compiler/source/project path receipt")
    machine = exactly("MACHINE ")
    require(len(machine)==1,f"{slot}: machine receipt")
    clock = exactly("CLOCK ")
    cm = re.fullmatch(r"CLOCK resolutionNs=(\d+) stopwatchHz=(\d+) tid=(\d+) managedThread=(\d+) gcCalibration=(\d+)",clock[0]) if len(clock)==1 else None
    require(cm is not None,f"{slot}: clock receipt")
    resolution,hz,tid,mt,cal = map(int,cm.groups())
    require(min(resolution,hz,tid,mt)>0 and 4096<=cal<=8192,f"{slot}: invalid clock/counter")
    packages = {}
    for s in exactly("PACKAGE "):
        name,version,source=s[8:].split("|")
        require(name not in packages and bool(version) and bool(source),f"{slot}: package duplication")
        packages[name]=(version,source)
    require(all(packages.get(name,("", ""))[0]==version for name,version in VERSIONS.items()),f"{slot}: effective pin mismatch")
    require(all(packages[name][1]=="Local" for name in ("com.sa.motion.unity","com.sa.unity")),f"{slot}: local source mismatch")
    assembly=exactly("ASSEMBLY ")
    require(len(assembly)==1 and re.fullmatch(r"ASSEMBLY Shape=[0-9a-f]{64} Probe=[0-9a-f]{64}",assembly[0]) is not None,f"{slot}: loaded assembly receipt")
    paths=exactly("LOADED_PATHS ")
    pm=re.fullmatch(r"LOADED_PATHS Shape=([A-Za-z0-9+/=]+) Probe=([A-Za-z0-9+/=]+)",paths[0]) if len(paths)==1 else None
    require(pm is not None,f"{slot}: loaded relative path receipt")
    names=("SA.Shape.dll","SA94.CostProbe.Tests.dll")
    loaded={}
    for name,encoded,field in zip(names,pm.groups(),assembly[0].split()[1:]):
        relative=base64.b64decode(encoded,validate=True).decode("utf-8")
        file=Path(relative)
        require(str(file)==relative and not file.is_absolute() and len(file.parts)>=2 and file.parts[0]=="Library"
                and ".." not in file.parts and file.name==name,f"{slot}: loaded relative path outside project Library")
        at=p/"project"
        for part in file.parts:
            at=at/part
            require(not at.is_symlink(),f"{slot}: loaded path aliased")
        pinned(at,field.split("=",1)[1])
        loaded[name]=relative
    expected_finish=f"COMPLETE slot={slot} samples={10 if stock else 35}"
    require(lines[-1]==expected_finish and len(exactly("COMPLETE "))==1,f"{slot}: incomplete receipt")
    warm=exactly("WARM ")
    require(warm==[f"WARM cohort={name} native=1 count=64 actualFirstStatus={'InvalidFrame' if stock and name not in COMMON else 'None'}" for name in NAMES],f"{slot}: warm/status controls")
    red=exactly("RED ")
    require(red==([f"RED cohort={name} actual=InvalidFrame count=64" for name in NAMES[2:]] if stock else []),f"{slot}: expected red controls")
    prep=exactly("PRETOUCH ")
    require(prep==[f"PRETOUCH cohort={name} calls=4096" for name in NAMES if name in measured],f"{slot}: full untimed preparation")
    bitrows={}
    for s in exactly("BITS "):
        bm=re.fullmatch(r"BITS cohort=([a-z0-9-]+) fields=(\d+) cases=9 data=([0-9a-f]+)",s)
        require(bm is not None,f"{slot}: malformed bit row")
        name,n,data=bm.groups(); fields=int(n)
        require(name in measured and name not in bitrows and fields==8+27*(17 if name=="mixed17" else 8)
                and len(data)==fields*9*8,f"{slot}: bit denominator")
        actual=hashlib.sha256(data.encode("ascii")).hexdigest()
        require(actual==MANAGED_BITS[name],f"{slot}: cross-runtime full-field bit drift {name} expected={MANAGED_BITS[name]} actual={actual}")
        bitrows[name]=data
    require(set(bitrows)==measured,f"{slot}: missing bit row")
    samples={}
    wanted=[]
    for name in NAMES:
        if name in measured:
            wanted += [(name,i) for i in range(5)]
    actual=[]
    for s in exactly("SAMPLE "):
        mm=re.fullmatch(r"SAMPLE cohort=([a-z0-9-]+) i=(\d+) calls=4096 cpuNs=(\d+) elapsedTicks=(\d+) gcBytes=0 collections=0,0,0 native=1 returned=4096",s)
        require(mm is not None,f"{slot}: invalid measured sample")
        name,i,cpu,ticks=mm.groups(); i,cpu,ticks=map(int,(i,cpu,ticks))
        require(cpu>=100*resolution and ticks>0,f"{slot}: unresolved clock")
        actual.append((name,i)); samples[(name,i)]=(cpu/4096, ticks*1e9/hz/4096)
    require(actual==wanted,f"{slot}: incomplete/duplicate/reordered samples")
    require(exactly("VERIFIED ")==[f"VERIFIED cohort={name} i={i}" for name,i in wanted],f"{slot}: missing output check")
    # Complete relative manifests/locks should be identical; do not normalize unexpected local path variations.
    manifest=obj(p/"manifest.json")
    lock=obj(p/"packages-lock.json")
    require(manifest.get("dependencies",{}).get("com.sa.motion.unity")=="file:../../source/packages/com.sa.motion.unity"
            and manifest.get("dependencies",{}).get("com.sa.unity")=="file:../../source/packages/com.sa.unity",f"{slot}: unexpected manifest")
    for name in VERSIONS:
        if name.startswith("com.sa."):
            row=lock.get("dependencies",{}).get(name,{})
            require(row.get("source")=="local" and row.get("depth")==0,f"{slot}: nonlocal or transitive SA pin")
    proof={"rawReceipt":sha(p/"shape-cost.txt"),"rawTest":sha(p/"test.json"),
           "manifest":sha(p/"manifest.json"),"lock":sha(p/"packages-lock.json"),
           "loaded":assembly[0],"sampleCount":len(samples),"stablePaths":path_line,
           "commit":ref,"tree":tree,"sourceIdentity":sha(identity),"loadedPaths":loaded,"artifact":sha(artifact),
           "shapeMath":MATH_SHA[arm],"permanentFixture":None if stock else sha(permanent),"parentDelta":parent_proof,
           **{key:sha(f) for key,f in initial.items()}}
    return {"host":header[0].split(" unity=",1)[1],"machine":machine[0],"clock":(resolution,hz),
            "packages":packages,"manifest":manifest,"lock":lock,"bits":bitrows,"samples":samples,"proof":proof}

def main():
    require(re.fullmatch(r"[0-9a-f]{40}",REFS["candidate"][0]) is not None
            and REFS["candidate"][0] not in (REFS["stock"][0],PARENT,"e0cf9a8ee6124357f9ebdcd2da1406d0370b2c14","d24f1b2934e54486d285b02361ce6a57306cf94f"),
            "candidate direct-child commit is not bound; no comparison")
    require(len(sys.argv)==2,"usage: compare.py <owned absolute scratch root>")
    root=Path(sys.argv[1])
    require(root.is_absolute() and root.is_dir() and root==root.resolve(strict=True), "expected canonical owned absolute scratch root")
    active=root/"active"
    require(not active.exists() and not active.is_symlink(),"active arm not archived; finish lifecycle before comparison")
    arms=[load(root,s) for s in SLOTS]
    for a in arms[1:]:
        for key in ("host","machine","clock","packages","manifest","lock"):
            require(a[key]==arms[0][key],f"matched host/graph mismatch: {key}")
        for key in ("manifest","lock","projectBefore","manifestBefore","lockBefore"):
            require(a["proof"][key]==arms[0]["proof"][key],f"matched raw package bytes differ: {key}")
        for key in COMMON:
            require(a["bits"][key]==arms[0]["bits"][key],f"ordinary full-field bit mismatch: {key}")
    for key in NAMES[2:]:
        require(arms[1]["bits"][key]==arms[2]["bits"][key],f"candidate repeated fallback bit mismatch: {key}")
    # Stable active path does not excuse any remaining byte difference.
    require(arms[0]["proof"]["loaded"].split()[1] != arms[1]["proof"]["loaded"].split()[1],
            "stock/candidate actual loaded Shape DLL hashes identical")
    require(arms[0]["proof"]["loaded"]==arms[3]["proof"]["loaded"]
            and arms[1]["proof"]["loaded"]==arms[2]["proof"]["loaded"],"same-arm loaded DLL identities differ: investigate rather than normalize")
    report={"scope":"thread CPU and elapsed per public ShapeRig.Evaluate in preallocated batched native IJob.Run; not crowd/GPU or whole-frame",
            "slotOrder":SLOTS,"proof":{s:a["proof"] for s,a in zip(SLOTS,arms)},"ordinary":{},"candidateOnlyAbsolute":{}}
    for name in NAMES:
        m=[]
        for a in arms:
            rows=[a["samples"][(name,i)] for i in range(5)] if (name,0) in a["samples"] else []
            m.append({"rawNsPerCall":rows,"cpuMedian":statistics.median(x[0] for x in rows),
                      "elapsedMedian":statistics.median(x[1] for x in rows)} if rows else None)
        if name in COMMON:
            report["ordinary"][name]={"slots":m,
                "pairCpuChangePct":[100*(m[1]["cpuMedian"]/m[0]["cpuMedian"]-1),100*(m[2]["cpuMedian"]/m[3]["cpuMedian"]-1)],
                "pairElapsedChangePct":[100*(m[1]["elapsedMedian"]/m[0]["elapsedMedian"]-1),100*(m[2]["elapsedMedian"]/m[3]["elapsedMedian"]-1)]}
        else:
            report["candidateOnlyAbsolute"][name]={"B1":m[1],"B2":m[2],"stock":"InvalidFrame; no relative speed"}
    print(json.dumps(report,indent=2))
    print("PAIRED_EVIDENCE_COMPLETE: review all adverse costs; no automatic merge or neutrality verdict")

if __name__=="__main__":
    try: main()
    except (ValueError,KeyError,IndexError,TypeError,OSError,binascii.Error) as exc:
        sys.exit("HOLD: "+str(exc))
