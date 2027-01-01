#!/usr/bin/env python3
import argparse
import hashlib
import json
import os
import pathlib
import re
import shlex
import shutil
import signal
import stat
import subprocess
import sys
import time
import uuid
import xml.etree.ElementTree as ET

BASE="d456f4da54c435f6959d3eb37a80d7f440fa92c3"
BRANCH="ci/101-decay-split-linux-r6"
TFMS=("net10.0","netstandard2.1")
STEP_PARTS=("checkout","source-head","restore","normal","build","strict","override","clean")
STEP_SEQUENCE=("sdk-version","sdk-runtimes")+tuple(part+"-"+tfm for tfm in TFMS for part in STEP_PARTS)
STEP_LABELS=frozenset(STEP_SEQUENCE)
ACTIVE_STEP_LABELS=frozenset(part+"-"+tfm for tfm in TFMS for part in ("restore","normal","build","strict","override"))
MOTION="SA.Motion.dll"
TEST="SA.Motion.Tests.dll"
CASE="SA.Motion.Tests.PoseDecayTests.WarmDecayDoesNotAllocate"
CASE_ID="f3889278-e4f1-c54f-04a8-dcb31c9de1cc"
HISTORICAL_IDS="0d820fc63f7acebd72be8666fbf146ff1574b4782d614ddaf29549acd1535e9a"
SOURCE_PINS={
  "Directory.Build.props": [
    "100644",
    "099b9ffb25cb64e3963c4274b9540e529ba28957",
    394
  ],
  "Directory.Build.targets": [
    "100644",
    "c5d91d57e8d6356c5277e21c42a625c799aa9815",
    340
  ],
  "README.md": [
    "100644",
    "45d4878dc5a44a608b901a7f343236f3a2f86fd8",
    6947
  ],
  "eng/dotnet_test.sh": [
    "100755",
    "b86f4f773081f9fffa1716e8f1dad3d7ec4bff21",
    1100
  ],
  "global.json": [
    "100644",
    "f3e8020d097667b57900f47affb3440e22f9ad08",
    79
  ],
  "src/Directory.Build.props": [
    "100644",
    "298d5c5e0c0bbaaf8b306d6954421e746c4d299c",
    659
  ],
  "src/SA.Motion/Inertialization/FramedPoseTransition.cs": [
    "100644",
    "9cf5c5b270eada0598c50eb114ad20a93fad4a81",
    1520
  ],
  "src/SA.Motion/Inertialization/PoseDecay.cs": [
    "100644",
    "6974bf96319ac34ed3240a952870efe6fe76bf6c",
    5240
  ],
  "src/SA.Motion/Inertialization/PoseTransition.cs": [
    "100644",
    "358964504647e84ede53293ff7dab7e54ce94e9f",
    6693
  ],
  "src/SA.Motion/Inertialization/ScalarDecay.cs": [
    "100644",
    "b8c1545af8e71aee8b62bd21d7f112cfc65c87d8",
    2327
  ],
  "src/SA.Motion/Inertialization/TransitionRequest.cs": [
    "100644",
    "1990c37493792c9ecc6f883d1ce91aeb475c6d7f",
    1635
  ],
  "src/SA.Motion/Kinematics/Aim.cs": [
    "100644",
    "0be7ed745fa6b1c61079e9654c60b10c55331b61",
    1091
  ],
  "src/SA.Motion/Kinematics/TwoBoneIK.cs": [
    "100644",
    "f07a1bc5d4320501e08af4ce9c99bcf99b6c02c7",
    4368
  ],
  "src/SA.Motion/Legs/FootHeight.cs": [
    "100644",
    "9a0c23eee0c4fab8e0ae5b7c614560e2338c2442",
    978
  ],
  "src/SA.Motion/Legs/Fulcrum.cs": [
    "100644",
    "54548b22b022473b6b6508a40299581247af51a4",
    4243
  ],
  "src/SA.Motion/Legs/LegParams.cs": [
    "100644",
    "44da81ce8784a93a3fa20751469e513036cb7112",
    5029
  ],
  "src/SA.Motion/Legs/LegParamsSpec.cs": [
    "100644",
    "1f57863ebdc4f6b59748a6b860789ba62df4f521",
    15434
  ],
  "src/SA.Motion/Legs/LegProfileText.cs": [
    "100644",
    "051bbde3ba39e6b3e1e7b73fc8049e65ad8f58a2",
    3743
  ],
  "src/SA.Motion/Legs/LegRig.cs": [
    "100644",
    "cb34b96f1716b43e67e43cb59dd8d5008d90e551",
    20455
  ],
  "src/SA.Motion/Legs/LegTypes.cs": [
    "100644",
    "020b541eb6fc7cce021e978b7259095498f732c6",
    2555
  ],
  "src/SA.Motion/Legs/Planting.cs": [
    "100644",
    "d95a3dd204bedf01972c4ebff14f822d77e7a307",
    2334
  ],
  "src/SA.Motion/Legs/SoftReach.cs": [
    "100644",
    "696b591a87b39e406b91ed78a235d08a5889d0ba",
    9078
  ],
  "src/SA.Motion/Mechanics/AngularSpring.cs": [
    "100644",
    "a85ae0bc39c2e877f2190d34a286b85153c1db0a",
    1055
  ],
  "src/SA.Motion/Mechanics/CriticalSpring.cs": [
    "100644",
    "49dfc21cd7bb03cdce8f960b132f8716bf608da8",
    1714
  ],
  "src/SA.Motion/Mechanics/DriveGains.cs": [
    "100644",
    "9afd1c8eac2122d7cbd4fae04305a664e09d5e03",
    250
  ],
  "src/SA.Motion/Mechanics/Float3x3.cs": [
    "100644",
    "ace54e4c03dfb9ec69df6ca75ee8dc9c874588f6",
    1732
  ],
  "src/SA.Motion/Mechanics/Frame.cs": [
    "100644",
    "5e2e116a191573e1be23f59ed915e15e116f8859",
    550
  ],
  "src/SA.Motion/Mechanics/Frames.cs": [
    "100644",
    "f2a8494aae95ed4e81f89961fb35aece935ff386",
    2399
  ],
  "src/SA.Motion/Mechanics/Inertia.cs": [
    "100644",
    "21b0d522ccdf1ff4ec20cdcd3b9895ac0cfd80a6",
    2217
  ],
  "src/SA.Motion/Mechanics/PoseDriveImpulse.cs": [
    "100644",
    "b8d80d79fcf37f331803ce10183a5b857f255935",
    2740
  ],
  "src/SA.Motion/Mechanics/QuaternionDrive.cs": [
    "100644",
    "1bc976ccc345ce108654fa0bcd6cad91ac2459fa",
    1792
  ],
  "src/SA.Motion/Mechanics/RotationError.cs": [
    "100644",
    "2fbee97b6f5d9fc8810dee72a85540bcfe9c7a62",
    705
  ],
  "src/SA.Motion/Mechanics/SoftLimits.cs": [
    "100644",
    "5b20cd5a048dc702023e2700fdb463352d0a3e14",
    7145
  ],
  "src/SA.Motion/Numerics/Float2.cs": [
    "100644",
    "cb43855072a9dbefb89ebbf08cce19f009cd1124",
    1506
  ],
  "src/SA.Motion/Numerics/Float3.cs": [
    "100644",
    "103fd6dc226b0b691c3366fdedbc9798c0477207",
    3526
  ],
  "src/SA.Motion/Numerics/Quaternion.cs": [
    "100644",
    "e71004bdc6e9cab6700c2c68e11e6c6ac5107db3",
    3530
  ],
  "src/SA.Motion/Numerics/RotationVector.cs": [
    "100644",
    "497d9e64f5275cc20b287aa59ba0d65a07fc3060",
    2113
  ],
  "src/SA.Motion/SA.Motion.csproj": [
    "100644",
    "2ec7cd36ab4fb452a8bd9d2cf717071100376975",
    486
  ],
  "src/SA.Motion/Tuning/ParamSpec.cs": [
    "100644",
    "d1479d2749d31fc396bc194726b216cc4f7ece1f",
    1385
  ],
  "tests/SA.Motion.Tests/AngularSpringTests.cs": [
    "100644",
    "36f464ed4282a3ea9bc896d7051b470292b9f7c0",
    3983
  ],
  "tests/SA.Motion.Tests/ContractTests.cs": [
    "100644",
    "2c8d2eff77562b05ceea095fcf85e464fcc7b4a9",
    12591
  ],
  "tests/SA.Motion.Tests/CorruptStateTests.cs": [
    "100644",
    "0b5eb01ae8267c38a28595bdd2d56a7844d9b321",
    1682
  ],
  "tests/SA.Motion.Tests/FootHeightTests.cs": [
    "100644",
    "981bcf9fb101d1bbfddbbb3445771f8bea6ab21f",
    1917
  ],
  "tests/SA.Motion.Tests/FramesTests.cs": [
    "100644",
    "528d17df6d3fd63cc40849cfdf37cf2dd81806d3",
    6556
  ],
  "tests/SA.Motion.Tests/HeelStrikeTests.cs": [
    "100644",
    "c5d229cb4284179802f4ec59196dba5e0bf7ce86",
    4040
  ],
  "tests/SA.Motion.Tests/HostExactTests.cs": [
    "100644",
    "04ce8167c2ff943dbd57c017f3e410077cf48000",
    8250
  ],
  "tests/SA.Motion.Tests/IKTests.cs": [
    "100644",
    "f7e194eea8678169820e3e41b7e5f903375bd05b",
    3834
  ],
  "tests/SA.Motion.Tests/InertiaTests.cs": [
    "100644",
    "08af10e3afc50f433593c887cfd53724137814dc",
    6074
  ],
  "tests/SA.Motion.Tests/InertializationTests.cs": [
    "100644",
    "b79402a31cc3982453ee0a0bd2657cc9a170ee66",
    14846
  ],
  "tests/SA.Motion.Tests/LegProfileTextTests.cs": [
    "100644",
    "9623f3b7304c3df173bec73e69e23f28827ef102",
    28434
  ],
  "tests/SA.Motion.Tests/LegTests.cs": [
    "100644",
    "7d5fd4f8994a34cf50617abc7afcd4e6a422c552",
    24842
  ],
  "tests/SA.Motion.Tests/LibraryUnderTest.cs": [
    "100644",
    "ce09aa156d9e3cbd4b251713a5f9976cc85d9e30",
    232
  ],
  "tests/SA.Motion.Tests/PlantFootingTests.cs": [
    "100644",
    "4f864a15819adb43a1b5db668fc37e287f19df60",
    3049
  ],
  "tests/SA.Motion.Tests/PlantSpeedTests.cs": [
    "100644",
    "38a98a82d8609923666006d35c835f2bf98c1bde",
    6970
  ],
  "tests/SA.Motion.Tests/PoseDecayTests.cs": [
    "100644",
    "cbf5b3de65826a96f06a4e7813ab47d0bc6a4b53",
    10415
  ],
  "tests/SA.Motion.Tests/QuaternionDriveTests.cs": [
    "100644",
    "c7d445a0d1a0ddead0d4269167f6583630e14c69",
    9916
  ],
  "tests/SA.Motion.Tests/ReadmeSampleTests.cs": [
    "100644",
    "007c442b350d4c869b4f7803f4fefb46d2e5bced",
    1415
  ],
  "tests/SA.Motion.Tests/SA.Motion.Tests.csproj": [
    "100644",
    "ae1e2f928e14cbaea5702a798654312e96ca3e53",
    709
  ],
  "tests/SA.Motion.Tests/SoftLimitsTests.cs": [
    "100644",
    "294cb9dbf26c4bee7b94fe40e76fc1f2b995a267",
    29830
  ],
  "tests/SA.Motion.Tests/ToeOffTests.cs": [
    "100644",
    "8895f09abe75aa67085818dfbde8ef37d9bf1353",
    5447
  ],
  "tests/SA.Motion.Tests/TotalityTests.cs": [
    "100644",
    "884c396a8e9a42b5df64a0f97a7577dfb6c21ea4",
    24541
  ],
  "tests/SA.Motion.Tests/TransitionEarlyOutTests.cs": [
    "100644",
    "08ae803593a545938f5e35075450ec6e2b1e9f5a",
    6816
  ],
  "tests/SA.Motion.Tests/TransitionRequestTests.cs": [
    "100644",
    "bd0669f4aa352b5cbf38f038cb6fd1a6e3addd82",
    8244
  ],
  "tests/SA.Motion.Tests/packages.lock.json": [
    "100644",
    "d361dce611af6c8c8087a92a08c24f9a164be832",
    3718
  ]
}
GIB=1024**3
STAGE_CAP=2*GIB
DISK_FLOOR=8*GIB
RECEIPT_MARGIN=4*1024**2
MEM_FLOOR=5480000
MEM_MARGIN=0
MAX_SAMPLE_GAP_NS=2_000_000_000
LOG_MAX=16*1024**2
INTERRUPTED=[]
NS="{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
class Hold(RuntimeError):
    pass
Path=pathlib.Path
GUARD_SHA="1a89944fbffdd5cf1eac220a66e4e3b13fac429811544d523ddd18bc2000488f"
def interrupt(signum, _frame):
    if not INTERRUPTED:
        INTERRUPTED.append(signum)

def not_interrupted():
    need(not INTERRUPTED, "INTERRUPTED")

def need(condition, code):
    if not condition:
        raise Hold(code)

def digest(path, algorithm="sha256"):
    h = hashlib.new(algorithm)
    with path.open("rb") as f:
        for b in iter(lambda: f.read(1024 * 1024), b""):
            h.update(b)
    return h.hexdigest()

def plain(path):
    need(path.is_file() and not path.is_symlink() and path.resolve() == path, "NONREGULAR_FILE")
    return path

def newfile(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    need(path.parent.resolve() == path.parent, "SYMLINK_PARENT")
    with path.open("xb") as f:
        f.write(data)
        f.flush()
        os.fsync(f.fileno())

def json_new(path, obj):
    newfile(path, (json.dumps(obj, sort_keys=True, indent=2) + "\n").encode())

def sync_directory(path):
    fd = os.open(path, os.O_RDONLY | os.O_DIRECTORY)
    try:
        os.fsync(fd)
    finally:
        os.close(fd)

def durable_json(path, obj):
    json_new(path, obj)
    sync_directory(path.parent)

def allocated(root):
    total = 0
    seen = set()
    for directory, dirs, files in os.walk(root, followlinks=False):
        for name in dirs + files:
            try:
                s = os.lstat(pathlib.Path(directory) / name)
            except FileNotFoundError:
                continue
            key = (s.st_dev, s.st_ino)
            if key not in seen:
                total += s.st_blocks * 512
                seen.add(key)
    return total

def memory_kib():
    m = re.search(r"^MemAvailable:\s+(\d+)\s+kB$", pathlib.Path("/proc/meminfo").read_text(), re.M)
    need(m is not None, "MEMORY_PROFILE")
    available = int(m.group(1))
    lines = pathlib.Path("/proc/self/cgroup").read_text().splitlines()
    v2 = [line.split("::", 1)[1] for line in lines if line.startswith("0::")]
    need(len(v2) == 1 and v2[0].startswith("/"), "CGROUP_PROFILE")
    base = pathlib.Path("/sys/fs/cgroup")
    cur = (base / v2[0].lstrip("/")).resolve()
    need((cur == base or base in cur.parents) and cur.is_dir(), "CGROUP_PROFILE")
    while True:
        if (cur / "memory.max").exists():
            maximum = (cur / "memory.max").read_text().strip()
            if maximum != "max":
                used = int((cur / "memory.current").read_text().strip())
                available = min(available, max(0, int(maximum) - used) // 1024)
        if cur == base:
            break
        cur = cur.parent
    return available

def proc_record(pid):
    try:
        data = pathlib.Path(f"/proc/{pid}/stat").read_text()
        rest = data[data.rfind(")") + 2:].split()
        return {"pid": pid, "state": rest[0], "ppid": int(rest[1]), "pgid": int(rest[2]), "sid": int(rest[3]), "start": int(rest[19])}
    except (FileNotFoundError, ProcessLookupError):
        return None

def all_procs():
    out = []
    for path in pathlib.Path("/proc").iterdir():
        if path.name.isdigit():
            rec = proc_record(int(path.name))
            if rec:
                out.append(rec)
    return out

def same_leader(saved):
    cur = proc_record(saved["pid"])
    return cur is not None and all(cur[k] == saved[k] for k in ("pid", "ppid", "pgid", "sid", "start")) and cur["ppid"] == os.getpid()

def session_live(saved):
    return [r for r in all_procs() if r["sid"] == saved["sid"] and r["pid"] != saved["pid"] and r["state"] != "Z"]

def competitors(own_sid=None):
    bad = []
    for p in all_procs():
        if p["sid"] == own_sid or p["state"] == "Z":
            continue
        try:
            name = pathlib.Path(f"/proc/{p['pid']}/exe").readlink().name
        except (FileNotFoundError, ProcessLookupError, PermissionError):
            continue
        if name.lower() in {"dotnet", "csc", "msbuild", "testhost", "unity", "unity.exe"}:
            bad.append([p["pid"], name])
    return bad

def resource(stage, admit=False, own_sid=None, count=False):
    free = shutil.disk_usage(stage).free
    mem = memory_kib()
    size = allocated(stage) if count else None
    not_interrupted()
    need(size is not None, "STAGE_CENSUS_REQUIRED")
    needed = DISK_FLOOR + RECEIPT_MARGIN + max(0, STAGE_CAP - size)
    need(free >= needed, "DISK_FLOOR")
    need(mem >= MEM_FLOOR + MEM_MARGIN, "MEMORY_FLOOR")
    need(size is None or size <= STAGE_CAP, "STAGE_CAP")
    bad = competitors(own_sid)
    need(not bad, "FOREIGN_MANAGED_PROCESS")
    return {"freeBytes": free, "memoryKiB": mem, "stageAllocatedBytes": size, "foreignManaged": bad}

class Runner:
    def __init__(self, helper, stage, sdk):
        self.helper,self.s,self.sdk=helper,stage,sdk
        self.r=stage/"receipts";self.r.mkdir()
        self.steps=[]
        self.d=sdk/"dotnet"
        for name in ("home","tmp","dotnet-home","packages","http-cache","nuget-scratch"):
            (stage/name).mkdir()
        self.env={"PATH":str(sdk)+":/usr/bin:/bin","DOTNET_ROOT":str(sdk),"DOTNET_ROOT_X64":str(sdk),"DOTNET_MULTILEVEL_LOOKUP":"0",
                  "HOME":str(stage/"home"),"TMPDIR":str(stage/"tmp"),"DOTNET_CLI_HOME":str(stage/"dotnet-home"),
                  "NUGET_PACKAGES":str(stage/"packages"),"NUGET_HTTP_CACHE_PATH":str(stage/"http-cache"),"NUGET_SCRATCH":str(stage/"nuget-scratch"),
                  "DOTNET_NOLOGO":"1","DOTNET_CLI_TELEMETRY_OPTOUT":"1","DOTNET_SKIP_FIRST_TIME_EXPERIENCE":"1",
                  "DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE":"true","DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER":"1","MSBUILDDISABLENODEREUSE":"1",
                  "UseSharedCompilation":"false","LANG":"C.UTF-8","LC_ALL":"C.UTF-8","DOTNET_CLI_UI_LANGUAGE":"en-US","GIT_CONFIG_NOSYSTEM":"1",
                  "GIT_CONFIG_GLOBAL":"/dev/null","GIT_TERMINAL_PROMPT":"0"}
        newfile(stage/"NuGet.Config",b'<configuration><packageSources><clear/><add key="nuget.org" value="https://api.nuget.org/v3/index.json"/></packageSources><fallbackPackageFolders><clear/></fallbackPackageFolders></configuration>\n')

    def reap_empty(self, process, saved, before_reap=None):
        for i in range(2):
            need(same_leader(saved), "LOST_SESSION_LEADER")
            lead = proc_record(process.pid)
            members = session_live(saved)
            tail = proc_record(process.pid)
            need(same_leader(saved), "LEADER_CHANGED_DURING_CENSUS")
            status = os.waitid(os.P_PID, process.pid, os.WEXITED | os.WNOHANG | os.WNOWAIT)
            if lead["state"] != "Z" or tail["state"] != "Z" or members or status is None or status.si_pid != process.pid:
                return None
            if i == 0 and before_reap is not None:
                before_reap()
        return process.wait(timeout=1)

    def finish_session(self, process, saved, deadline, log, require_active, started_ns):
        need(signal.getsignal(signal.SIGCHLD) == signal.SIG_DFL, "SIGCHLD_POLICY")
        previous = started_ns
        evidence = {"samples": 0, "activeSamples": 0, "terminalSample": False, "maxGapNs": 0,
                    "gapLimitNs": MAX_SAMPLE_GAP_NS, "minMemoryKiB": None, "minDiskBytes": None, "peakObservedStageBytes": 0}
        def observe(active, terminal=False):
            nonlocal previous
            v = resource(self.s, own_sid=saved["sid"], count=True)
            now = time.monotonic_ns()
            gap = now - previous
            need(0 < gap <= MAX_SAMPLE_GAP_NS, "SAMPLE_GAP")
            previous = now
            need(same_leader(saved),"LEADER_CHANGED_DURING_RESOURCE_SAMPLE")
            members_after=session_live(saved)
            need(all(x["pgid"]==saved["pgid"] for x in members_after),"UNOWNED_SUBGROUP_AFTER_RESOURCE_SAMPLE")
            active_after=proc_record(process.pid)["state"]!="Z" or bool(members_after)
            need(not terminal or not active_after,"LIVE_AFTER_TERMINAL_SAMPLE")
            evidence["samples"] += 1
            evidence["activeSamples"] += int(active and active_after)
            evidence["terminalSample"] |= terminal
            evidence["maxGapNs"] = max(evidence["maxGapNs"], gap)
            for key, value in (("minMemoryKiB", v["memoryKiB"]), ("minDiskBytes", v["freeBytes"])):
                evidence[key] = value if evidence[key] is None else min(evidence[key], value)
            evidence["peakObservedStageBytes"] = max(evidence["peakObservedStageBytes"], v["stageAllocatedBytes"])
            need(log.stat().st_size <= LOG_MAX, "LOG_LIMIT")
            not_interrupted()
            need(time.monotonic() < deadline, "STEP_TIMEOUT")
        while True:
            need(same_leader(saved), "LOST_SESSION_LEADER")
            members = session_live(saved)
            need(all(x["pgid"] == saved["pgid"] for x in members), "UNOWNED_SUBGROUP")
            active = proc_record(process.pid)["state"] != "Z" or bool(members)
            observe(active)
            done = self.reap_empty(process, saved, lambda: observe(False, True))
            if done is not None:
                gap = time.monotonic_ns() - previous
                need(0 < gap <= MAX_SAMPLE_GAP_NS and evidence["terminalSample"], "TERMINAL_SAMPLE_GAP")
                evidence["maxGapNs"] = max(evidence["maxGapNs"], gap)
                need(not require_active or evidence["activeSamples"] > 0, "NO_ACTIVE_MANAGED_SAMPLE")
                not_interrupted()
                need(time.monotonic() < deadline, "STEP_TIMEOUT")
                evidence["emptySessionScans"] = 2
                return done, evidence
            time.sleep(.2)

    def stop_session(self, process, saved):
        try:
            if not same_leader(saved):
                return "LEADER_UNPROVEN_NO_SIGNAL"
            for sig in (signal.SIGTERM, signal.SIGKILL):
                need(same_leader(saved), "LEADER_UNPROVEN_NO_SIGNAL")
                done = self.reap_empty(process, saved)
                if done is not None:
                    return "REAPED_EMPTY_SESSION"
                members = session_live(saved)
                if any(x["pgid"] != saved["pgid"] for x in members):
                    return "SUBGROUP_UNPROVEN_NO_SIGNAL"
                need(same_leader(saved), "LEADER_CHANGED_BEFORE_SIGNAL")
                try:
                    os.killpg(saved["pgid"], sig)
                except ProcessLookupError:
                    pass
                until = time.monotonic() + 5
                while time.monotonic() < until:
                    need(same_leader(saved), "LEADER_UNPROVEN_NO_SIGNAL")
                    done = self.reap_empty(process, saved)
                    if done is not None:
                        return "REAPED_EMPTY_SESSION"
                    members = session_live(saved)
                    if any(x["pgid"] != saved["pgid"] for x in members):
                        return "SUBGROUP_UNPROVEN_NO_SIGNAL"
                    time.sleep(.1)
            done = self.reap_empty(process, saved)
            return "REAPED_EMPTY_SESSION" if done is not None else "SESSION_RETAINED_HOLD"
        except BaseException:
            return "SESSION_CUSTODY_UNKNOWN_NO_RELEASE"

    def run(self, label, args, cwd=None, env=None, timeout=180, output=None, allow_red=False):
        need(label in STEP_LABELS and len(self.steps)<len(STEP_SEQUENCE) and label==STEP_SEQUENCE[len(self.steps)],"STEP_LABEL")
        need(signal.getsignal(signal.SIGCHLD) == signal.SIG_DFL, "SIGCHLD_POLICY")
        self.steps.append(label)
        cwd = cwd or self.s
        need(cwd.resolve() == cwd and (cwd == self.s or self.s in cwd.parents), "STEP_CWD")
        before = resource(self.s, admit=True, count=True)
        log = self.r / (label + ".log")
        argv = [str(a) for a in args]
        command = {"label": label, "argv": argv, "cwd": str(cwd), "before": before, "gcEnv": {k:v for k,v in (env or self.env).items() if k.lower() in ("dotnet_gcconcurrent","sa101_receipt_dir","dotnet_host_tracefile")}}
        durable_json(self.r / (label + ".command.json"), command)
        p = None
        leader = None
        try:
            with log.open("xb") as err:
                out = output.open("xb") if output is not None else err
                try:
                    not_interrupted()
                    launch = resource(self.s, admit=True, count=True)
                    started_ns = time.monotonic_ns()
                    p = subprocess.Popen(argv, cwd=cwd, env=env or self.env, stdin=subprocess.DEVNULL,
                                         stdout=out, stderr=err if output else subprocess.STDOUT,
                                         start_new_session=True)
                    leader = proc_record(p.pid)
                    need(leader is not None and leader["ppid"] == os.getpid() and leader["sid"] == p.pid and leader["pgid"] == p.pid, "SESSION_ADMISSION")
                    durable_json(self.r / (label + ".started.json"), {"leader": leader, "admission": launch, "sampleGapLimitNs": MAX_SAMPLE_GAP_NS})
                    must_observe = label in ACTIVE_STEP_LABELS
                    code, observations = self.finish_session(p, leader, time.monotonic() + timeout, log, must_observe, started_ns)
                finally:
                    if output is not None:
                        out.flush()
                        os.fsync(out.fileno())
                        out.close()
                    err.flush()
                    os.fsync(err.fileno())
            after = resource(self.s, count=True)
            durable_json(self.r / (label + ".post.json"), {"leader": leader, "exit": code, "terminalNoLiveSession": True,
                     "leaderReaped": True, "observations": observations, "after": after,
                     "logSHA256": digest(log), "outputSHA256": digest(output) if output else None})
            print(f"SA101_DUAL_STEP {label} exit={code}", flush=True)
            need(code == 0 or (allow_red and code == 1), "STEP_NONZERO_" + label.upper())
            return code, log
        except BaseException as e:
            cleanup = "NO_UNREAPED_PROVEN_SESSION"
            if p is not None and p.returncode is None:
                cleanup = self.stop_session(p, leader) if leader is not None else "LEADER_UNPROVEN_NO_SIGNAL"
            unresolved = p is not None and p.returncode is None
            try:
                if not (self.r / (label + ".post.json")).exists():
                    durable_json(self.r / (label + ".post.json"), {"leader": leader, "failure": str(e) if isinstance(e, Hold) else type(e).__name__,
                                 "cleanup": cleanup, "leaderReaped": p is not None and p.returncode is not None,
                                 "signalsReceived": INTERRUPTED, "noAutomaticRelease": unresolved,
                                 "logSHA256": digest(log) if log.is_file() else None})
                if unresolved:
                    durable_json(self.r / "verdict.json", {"status": "HOLD", "reason": "UNRESOLVED_OWNED_SESSION",
                                 "step": label, "leader": leader, "cleanup": cleanup, "signalsReceived": INTERRUPTED,
                                 "noRetry": True, "retainSlotUntilTerminal": True, "noAutomaticRelease": True})
                    print("SA101_DUAL_HOLD UNRESOLVED_OWNED_SESSION", flush=True)
            finally:
                if unresolved:
                    os._exit(79)
            raise


def blob(data):
    return hashlib.sha1(b"blob "+str(len(data)).encode()+b"\0"+data).hexdigest()

def sha(data):
    return hashlib.sha256(data).hexdigest()

def canonical(obj):
    return json.dumps(obj,sort_keys=True,separators=(",",":"),ensure_ascii=False).encode()

def json_read(path):
    return json.loads(plain(path).read_bytes())

def inventory(root):
    need(root.is_dir() and root.resolve()==root,"IMAGE_DIRECTORY")
    d={}
    for f in sorted(root.rglob("*")):
        need(not f.is_symlink(),"IMAGE_LINK")
        if f.is_dir():continue
        plain(f)
        d[f.relative_to(root).as_posix()]=[f.stat().st_size,digest(f)]
    return d

def check_sources(source, augmented=False, replacement=None, guard=None):
    actual={p.relative_to(source).as_posix() for d in ("src/SA.Motion","tests/SA.Motion.Tests") for p in (source/d).rglob("*")
        if p.is_file() and not any(x in ("bin","obj") for x in p.relative_to(source/d).parts)}
    expected={p for p in SOURCE_PINS if p.startswith(("src/SA.Motion/","tests/SA.Motion.Tests/"))}
    if augmented:expected.add("tests/SA.Motion.Tests/VerifiedBlockingDecay.cs")
    need(actual==expected,"SOURCE_CENSUS")
    for n,(mode,git,size) in SOURCE_PINS.items():
        b=plain(source/n).read_bytes()
        if augmented and n=="tests/SA.Motion.Tests/PoseDecayTests.cs":
            need(b==replacement,"DIAGNOSTIC_ANNOTATION")
        else:need(len(b)==size and blob(b)==git,"SOURCE_BLOB")
    if augmented:need(plain(source/"tests/SA.Motion.Tests/VerifiedBlockingDecay.cs").read_bytes()==guard,"GUARD_SOURCE")

def graph(source, tfm, stage):
    test=source/"tests/SA.Motion.Tests/obj/project.assets.json"
    motion=source/"src/SA.Motion/obj/project.assets.json"
    lock=json_read(source/"tests/SA.Motion.Tests/packages.lock.json")["dependencies"]["net10.0"]
    a=json_read(test);p=json_read(motion)
    desired={k.lower()+"/"+v["resolved"]:v["contentHash"] for k,v in lock.items() if v["type"]!="Project"}
    libs={k.lower():v["sha512"] for k,v in a["libraries"].items() if v["type"]=="package"}
    need(libs==desired and len(libs)==13,"LOCKED_TEST_GRAPH")
    need(set(a["targets"])=={"net10.0"} and {k for k,v in a["libraries"].items() if v["type"]=="project"}=={"SA.Motion/0.1.0"},"MOTION_PROJECT_GRAPH")
    framework=".NETCoreApp,Version=v10.0" if tfm=="net10.0" else ".NETStandard,Version=v2.1"
    need(a["targets"]["net10.0"]["SA.Motion/0.1.0"]["framework"]==framework,"SELECTED_PRODUCT_FRAMEWORK")
    need(set(p["targets"])==({"net10.0","netstandard2.1"} if tfm=="net10.0" else {"netstandard2.1"}),"PRODUCT_TARGETS")
    cache={}
    for project,doc in ((test,a),(motion,p)):
        r=doc["project"]["restore"]
        need(Path(r["packagesPath"])==stage/"packages" and {Path(x) for x in doc["packageFolders"]}=={stage/"packages"} and
             r["configFilePaths"]==[str(stage/"NuGet.Config")] and set(r["sources"])=={"https://api.nuget.org/v3/index.json"},"RESTORE_SOURCE")
        for k,v in doc["libraries"].items():
            if v["type"]!="package":continue
            key=k.lower();folder=stage/"packages"/key
            n,ver=key.split("/");archive=plain(folder/(n+"."+ver+".nupkg"))
            meta=json_read(folder/".nupkg.metadata")
            need(meta["contentHash"]==v["sha512"],"PACKAGE_CONTENT_HASH")
            import base64
            rh=base64.b64encode(bytes.fromhex(digest(archive,"sha512"))).decode()
            need(plain(folder/(archive.name+".sha512")).read_text().strip()==rh,"PACKAGE_RAW_SHA")
            cache[key]={"contentHash":meta["contentHash"],"metadataSHA256":digest(plain(folder/".nupkg.metadata")),"archiveRawSHA512":rh,"archiveSHA256":digest(archive)}
    return {"testAssets":digest(test),"motionAssets":digest(motion),"testPackages":libs,
            "packageArchives":cache,"selectedFramework":framework}

def trie(path, image, expected_n, expected_guard=None):
    raw=plain(path).read_bytes()
    need(len(raw)<=8*1024**2 and b"<!DOCTYPE" not in raw.upper() and b"<!ENTITY" not in raw.upper(),"TRX_SIZE")
    r=ET.fromstring(raw);need(r.tag==NS+"TestRun","TRX_ROOT")
    rid=r.attrib["id"];need(uuid.UUID(rid).int!=0,"TRX_RUN_ID")
    rows=r.findall(NS+"Results/"+NS+"UnitTestResult");defs=r.findall(NS+"TestDefinitions/"+NS+"UnitTest");entries=r.findall(NS+"TestEntries/"+NS+"TestEntry")
    summary=r.find(NS+"ResultSummary");counts=summary.find(NS+"Counters").attrib
    need(len(rows)==len(defs)==len(entries)==expected_n and int(counts["total"])==int(counts["executed"])==expected_n,"TRX_DISCOVERY")
    need(all(int(v)==0 for k,v in counts.items() if k not in ("total","executed","passed","failed")),"TRX_SKIP_OR_ERROR")
    failures={};ids={};executions={}
    for row in rows:
        d=row.attrib;name=d["testName"];tid=d["testId"];eid=d["executionId"]
        need(name not in ids and tid not in ids.values() and eid not in executions and uuid.UUID(tid).int and uuid.UUID(eid).int and d["outcome"] in ("Passed","Failed"),"TRX_DISTINCT_CASE")
        ids[name]=tid;executions[eid]=(tid,d["testListId"])
        err=row.find(NS+"Output/"+NS+"ErrorInfo")
        need(not row.findtext(NS+"Output/"+NS+"StdErr",default="").strip(),"TRX_ROW_STDERR")
        if d["outcome"]=="Failed":
            need(err is not None,"TRX_FAILURE_DETAILS")
            failures[name]={"message":err.findtext(NS+"Message",default=""),"stack":err.findtext(NS+"StackTrace",default="")}
        else:need(err is None,"TRX_PASS_WITH_ERROR")
    need(int(counts["failed"])==len(failures) and int(counts["passed"])==expected_n-len(failures),"TRX_COUNT")
    if failures:need(summary.get("outcome")=="Failed","TRX_FAILED_SUMMARY")
    else:need(summary.get("outcome")=="Completed","TRX_PASSED_SUMMARY")
    seen=set()
    for d in defs:
        a=d.attrib;t=d.find(NS+"TestMethod");eid=d.find(NS+"Execution").attrib["id"]
        need(a["name"] in ids and ids[a["name"]]==a["id"] and a["id"] not in seen and a["storage"]==str(image/TEST).lower() and
             t.get("codeBase")==str(image/TEST) and t.get("adapterTypeName")=="executor://xunit/VsTestRunner3/netcore/" and eid in executions and executions[eid][0]==a["id"],"TRX_IMAGE_JOIN")
        seen.add(a["id"])
    ent=[(x.get("executionId"),(x.get("testId"),x.get("testListId"))) for x in entries]
    need(len(set(eid for eid,_ in ent))==expected_n and dict(ent)==executions,"TRX_EXECUTION_JOIN")
    banner=summary.findtext(NS+"Output/"+NS+"StdOut",default="")
    need(len(re.findall(r"xUnit.net VSTest Adapter v3\.1\.5\+1b188a7b0a \(64-bit \.NET 10\.0\.16\)",banner))==1,"ACTUAL_TEST_ADAPTER_RUNTIME")
    need(summary.find(NS+"Output/"+NS+"ErrorInfo") is None and not summary.findtext(NS+"Output/"+NS+"StdErr",default="").strip(),"TRX_AGGREGATE_ERROR")
    reports=[]
    for info in summary.findall(NS+"RunInfos/"+NS+"RunInfo"):
        m=re.fullmatch(r"\[xUnit\.net \d\d:\d\d:\d\d\.\d\d\]     (.+) \[FAIL\]",info.findtext(NS+"Text",default=""))
        need(info.get("outcome")=="Error" and len(info)==1 and m is not None,"TRX_UNEXPECTED_RUNINFO")
        reports.append(m.group(1))
    need(sorted(reports)==sorted(failures),"TRX_FAILURE_RUNINFO_BIJECTION")
    if expected_n==354:
        d=json.dumps(sorted([k,v] for k,v in ids.items()),separators=(",",":"),ensure_ascii=False).encode()
        need(sha(d)==HISTORICAL_IDS and ids[CASE]==CASE_ID,"UNMODIFIED_NORMAL_354")
    else:
        need(ids=={CASE:CASE_ID},"EXACT_STRICT_CASE")
        if expected_guard:
            need(set(failures)=={CASE} and failures[CASE]["message"].count("SA101_EFFECTIVE_CONCURRENT_GC_MUST_BE_FALSE")==1
                and "VerifiedBlockingDecay.Check" in failures[CASE]["stack"] and "PoseDecayTests.WarmDecayDoesNotAllocate" in failures[CASE]["stack"] and
                "Assert.Equal() Failure" not in failures[CASE]["message"],"EXPECTED_EFFECTIVE_OVERRIDE_RED")
        else:need(not failures,"STRICT_ZERO_FAILURE")
    return {"passed":expected_n-len(failures),"failed":len(failures),"failures":failures,"runId":rid,
            "executionIds":sorted(executions),"identities":sha(canonical(sorted([k,v] for k,v in ids.items()))),"trxSHA256":sha(raw)}

def hosttrace(path,sdk,host):
    raw=plain(path).read_bytes();need(len(raw)<=16*1024**2,"DIAGNOSTIC_HOSTTRACE_LIMIT")
    lines=raw.decode().splitlines()
    directory=sdk/"sdk/10.0.405"
    expected=[(directory,"dotnet"),(directory,"vstest.console"),(host,"testhost")]
    a=[x for x in lines if x.startswith("-- arguments_t:")]
    l=[x for x in lines if x.startswith("Launch host:")]
    need(len(a)==len(l)==3,"DIAGNOSTIC_HOSTTRACE_CENSUS")
    for i,(root,stem) in enumerate(expected):
        app=root/(stem+".dll")
        deps=root/((TEST[:-4] if stem=="testhost" else stem)+".deps.json")
        need(a[i]==f"-- arguments_t: app_root='{root}/' deps='{deps}' mgd_app='{app}'" and l[i].startswith(f"Launch host: {sdk/'dotnet'}, app: {app}, argc: ") and lines.index(a[i])<lines.index(l[i]),"DIAGNOSTIC_HOSTTRACE_LAUNCH")
    want=f"Chose FX version [{sdk/'shared/Microsoft.NETCore.App/10.0.16'}]"
    need([x for x in lines if x.startswith("Chose FX version [")]==[want]*3,"DIAGNOSTIC_HOSTTRACE_RUNTIME")
    for name in ("testhost.dll",MOTION,"xunit.assert.dll"):
        e=[x.split(", AssemblyVersion:",1)[0] for x in lines if x.startswith("Adding tpa entry: ") and x.split(", AssemblyVersion:",1)[0].endswith("/"+name)]
        need(e==["Adding tpa entry: "+str(host/name)],"DIAGNOSTIC_HOSTTRACE_TPA")
    return sha(raw)

def selected(tfm):
    return ["-p:SaLibraryFramework=netstandard2.1"] if tfm=="netstandard2.1" else []

def run_tfm(run,tfm,guard):
    s=run.s/r"source"/tfm
    s.parent.mkdir(exist_ok=True)
    run.run("checkout-"+tfm,["git","-C",run.helper,"worktree","add","--detach",s,BASE],timeout=120)
    _,head=run.run("source-head-"+tfm,["git","-C",s,"rev-parse","HEAD"])
    need(head.read_text().strip()==BASE,"EXACT_ACCEPTED_SOURCE")
    check_sources(s)
    project=s/"tests/SA.Motion.Tests/SA.Motion.Tests.csproj"
    expr=selected(tfm);common=["--configuration","Release","--no-restore","--disable-build-servers","-m:1","-p:UseSharedCompilation=false",*expr]
    out=project.parent/"bin/Release/net10.0"
    result=run.r/(tfm+"-normal");result.mkdir()
    run.run("restore-"+tfm,[run.d,"restore",project,"--force","--locked-mode","--configfile",run.s/"NuGet.Config",*expr],cwd=s,timeout=300)
    before_graph=graph(s,tfm,run.s)
    code,_=run.run("normal-"+tfm,[run.d,"test",project,*common,"--logger","trx;LogFileName=actual.trx","--results-directory",result],cwd=s,timeout=300,allow_red=True)
    normal=trie(result/"actual.trx",out,354)
    need(code==(1 if normal["failed"] else 0),"NORMAL_PROCESS_EXIT")
    check_sources(s);need(graph(s,tfm,run.s)==before_graph,"NORMAL_GRAPH_CHANGED")
    normal_image=inventory(out)
    normal_copy=run.s/"normal"/tfm
    normal_copy.parent.mkdir(exist_ok=True);shutil.copytree(out,normal_copy)
    need(inventory(normal_copy)==normal_image,"NORMAL_IMAGE_COPY")
    runtime=TEST[:-4]+".runtimeconfig.json";deps=TEST[:-4]+".deps.json"
    rt=json_read(out/runtime)
    need(rt["runtimeOptions"]["tfm"]=="net10.0" and ("System.GC.Concurrent" not in rt["runtimeOptions"].get("configProperties",{})),"ORIGINAL_DEFAULT_RUNTIME_CONFIG")
    runtime_lib=s/"src/SA.Motion/bin/Release"/tfm/MOTION
    need(digest(plain(runtime_lib))==normal_image[MOTION][1] and digest(runtime_lib.with_suffix(".pdb"))==normal_image["SA.Motion.pdb"][1],"SELECTED_MOTION_IMAGE")
    selected_marker=b".NETCoreApp,Version=v10.0" if tfm=="net10.0" else b".NETStandard,Version=v2.1"
    need(selected_marker in runtime_lib.read_bytes(),"ACTUAL_PRODUCT_TFM")
    decay=project.parent/"PoseDecayTests.cs";original=plain(decay).read_bytes()
    anchor=b"    public void WarmDecayDoesNotAllocate()\n    {\n"
    end=b"        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);\n        Assert.True(pose.Position.X > 0);\n    }"
    need(original.count(anchor)==original.count(end)==1 and original.index(anchor)<original.index(end),"ORIGINAL_STRICT_METHOD_ANCHOR")
    before=b'        VerifiedBlockingDecay.Check("before");\n'
    after=b'        VerifiedBlockingDecay.Check("after");\n'
    replacement=original.replace(anchor,anchor+before).replace(end,end[:-5]+after+end[-5:])
    need(replacement.replace(before,b"").replace(after,b"")==original,"UNCHANGED_TEST_LOGIC")
    new=project.parent/"VerifiedBlockingDecay.cs"
    need(not new.exists(),"GUARD_FRESH")
    decay.write_bytes(replacement);newfile(new,guard)
    check_sources(s,True,replacement,guard)
    need(digest(plain(out/runtime))==normal_image[runtime][1],"NORMAL_RUNTIME_CONFIG_CUSTODY")
    (out/runtime).unlink()
    need(not (out/runtime).exists(),"FRESH_DIAGNOSTIC_RUNTIME_CONFIG")
    _,log=run.run("build-"+tfm,[run.d,"build",project,*common,"-warnaserror","-v:normal","-p:BuildProjectReferences=false","-p:ConcurrentGarbageCollection=false"],cwd=s,timeout=300)
    built=log.read_text()
    need(re.findall(r"(?m)^\s*(\d+) Warning\(s\)\s*$",built)==["0"] and re.findall(r"(?m)^\s*(\d+) Error\(s\)\s*$",built)==["0"] and built.count("Build succeeded.")==1,"DIAGNOSTIC_BUILD")
    csc=run.sdk/"sdk/10.0.405/Roslyn/bincore/csc"
    cscdll=csc.with_suffix(".dll")
    cmds=[shlex.split(x.strip()) for x in built.splitlines() if (x.strip().startswith(str(csc)+" ") or x.strip().startswith(str(run.d)+" ") and str(cscdll) in x) and "/out:" in x]
    need(len(cmds)==1,"ONE_DIAGNOSTIC_TEST_COMPILER")
    argv=cmds[0]
    need(argv[0]==str(csc) or argv[:3]==[str(run.d),"exec",str(cscdll)] or argv[:2]==[str(run.d),str(cscdll)],"ACTUAL_PINNED_COMPILER")
    sources={(project.parent/x).resolve() for x in argv if x.endswith(".cs")}
    selected_ref=s/"src/SA.Motion/obj/Release/net10.0/ref/SA.Motion.dll" if tfm=="net10.0" else runtime_lib
    actual_refs=[(project.parent/x.split(":",1)[1]).resolve() for x in argv if x.startswith("/reference:") and Path(x.split(":",1)[1]).name==MOTION]
    need(decay in sources and new in sources and not any(p.is_relative_to(s/"src/SA.Motion") for p in sources) and
         actual_refs==[selected_ref] and plain(selected_ref).is_file(),"ONLY_TEST_COMPILED_WITH_SELECTED_MOTION_REF")
    need(graph(s,tfm,run.s)==before_graph,"DIAGNOSTIC_GRAPH_CHANGED")
    diag_image=inventory(out)
    delta={k for k in set(normal_image)|set(diag_image) if normal_image.get(k)!=diag_image.get(k)}
    intended={TEST,TEST[:-4]+".pdb",runtime}
    need(delta==intended and digest(plain(out/deps))==normal_image[deps][1],"ONLY_TEST_AND_GC_CONFIG_DELTA")
    rt2=json_read(out/runtime);config=rt2["runtimeOptions"]["configProperties"]
    need(config.pop("System.GC.Concurrent") is False and rt2==rt,"EXACT_TEST_RUNTIME_CONFIG_DELTA")
    check_sources(s,True,replacement,guard)
    positive=run.s/"strict"/tfm;negative=run.s/"override"/tfm
    positive.parent.mkdir(exist_ok=True);negative.parent.mkdir(exist_ok=True)
    for dest in (positive,negative):
        shutil.copytree(normal_copy,dest)
        for n in intended:shutil.copyfile(out/n,dest/n)
        need(inventory(dest)==diag_image,"MATCHED_DIAGNOSTIC_IMAGE")
    need(inventory(normal_copy)==normal_image and digest(runtime_lib)==normal_image[MOTION][1],"NORMAL_AND_PRODUCT_CUSTODY")
    decay.write_bytes(original);new.unlink()
    check_sources(s)
    strict={}
    for mode,host,want in (("strict",positive,True),("override",negative,False)):
        receipts=run.r/(tfm+"-"+mode);receipts.mkdir()
        profile=dict(run.env)
        profile["DOTNET_gcConcurrent"]="0" if want else "1"
        profile["SA101_RECEIPT_DIR"]=str(receipts)
        profile["DOTNET_HOST_TRACE"]="1"
        profile["DOTNET_HOST_TRACEFILE"]=str(receipts/"hosttrace.txt")
        profile["DOTNET_HOST_TRACE_VERBOSITY"]="4"
        code,_=run.run(mode+"-"+tfm,[run.d,"vstest",host/TEST,"--TestCaseFilter:FullyQualifiedName="+CASE,"--Logger:trx;LogFileName=actual.trx","--ResultsDirectory:"+str(receipts/"results")],cwd=host,env=profile,timeout=180,allow_red=not want)
        need(code==(0 if want else 1),"EXPECTED_STRICT_OR_OVERRIDE_EXIT")
        tr=trie(receipts/"results/actual.trx",host,1,expected_guard=not want)
        original_census={p.name for p in receipts.iterdir()}
        need(original_census==({"before.json","after.json","results","hosttrace.txt"} if want else {"before.json","results","hosttrace.txt"}),"DIAGNOSTIC_RECEIPT_CENSUS")
        guards=[]
        for phase in ("before","after"):
            if not (receipts/(phase+".json")).exists():continue
            x=json_read(receipts/(phase+".json"))
            need(x["phase"]==phase and x["method"]==CASE and x["runtime"]==".NET 10.0.16" and
                 x["declaredFound"] is True and x["declaredConcurrent"] is False and x["effectiveConcurrent"] is (not want) and x["requested"]==("0" if want else "1") and
                 type(x["process"]) is int and x["process"]>1 and type(x["thread"]) is int and x["thread"]>0 and type(x["serverGC"]) is bool,"ACTUAL_EFFECTIVE_CONCURRENT_GC")
            for key,name in (("test",TEST),("motion",MOTION),("assertion","xunit.assert.dll")):
                need(x[key]==str(host/name) and x[key+"SHA256"]==diag_image[name][1],"ACTUAL_LOADED_ASSEMBLY")
            guards.append(x)
        need(len(guards)==(2 if want else 1) and len({x["process"] for x in guards})==len({x["thread"] for x in guards})==len({x["serverGC"] for x in guards})==1,"ACTUAL_DIAGNOSTIC_PROCESS")
        strict[mode]={"trx":tr,"guards":guards,"trace":hosttrace(receipts/"hosttrace.txt",run.sdk,host)}
        need(inventory(host)==diag_image,"RUNTIME_CARRIER_CHANGED")
    need(strict["strict"]["guards"][0]["process"]!=strict["override"]["guards"][0]["process"] and
         strict["strict"]["guards"][0]["serverGC"]==strict["override"]["guards"][0]["serverGC"],"MATCHED_SEPARATE_PROCESSES")
    need(inventory(normal_copy)==normal_image and graph(s,tfm,run.s)==before_graph,"FINAL_ORDINARY_CUSTODY")
    _,status=run.run("clean-"+tfm,["git","-C",s,"status","--porcelain","--untracked-files=all"],timeout=30)
    need(not status.read_text().strip(),"ACCEPTED_SOURCE_RESTORED")
    artifact={"normal":normal,"strict":strict["strict"],"override":strict["override"],"graph":before_graph,
              "normalImage":normal_image,"diagnosticImage":diag_image,"annotationSHA256":sha(replacement),"originalMethodSourceSHA256":sha(original),"diagnosticCompileArgvSHA256":sha(canonical(argv))}
    durable_json(run.r/(tfm+"-matrix.json"),artifact)
    print("SA101_TFM",tfm,"normal",normal["passed"],"/354","strict=1/1","override=exact-guard-red",flush=True)
    return artifact

def ownership(stage, helper):
    env=os.environ
    need(env.get("GITHUB_REPOSITORY")=="IAFahim/sa" and env.get("GITHUB_REF")=="refs/heads/"+BRANCH and
         env.get("GITHUB_EVENT_NAME")=="push" and env.get("GITHUB_RUN_ATTEMPT")=="1" and
         re.fullmatch(r"[1-9][0-9]*",env.get("GITHUB_RUN_ID","")) and re.fullmatch(r"[0-9a-f]{40}",env.get("GITHUB_SHA","")),"OWNED_FIRST_PUSH_IDENTITY")
    need(stage.resolve()==stage and stage.parent==Path(env["RUNNER_TEMP"]) and stage.name=="sa101-split" and
         helper==Path(env["GITHUB_WORKSPACE"]) and helper.resolve()==helper and stage.is_dir() and not stage.is_symlink(),"OWNED_CANONICAL_STAGE")
    s=stage.stat()
    need(s.st_uid==os.getuid() and stat.S_IMODE(s.st_mode)==0o700,"OWNED_STAGE_MODE")
    return {"base":BASE,"run":env["GITHUB_RUN_ID"],"attempt":"1","sha":env["GITHUB_SHA"],"path":str(stage),"uid":s.st_uid,
            "dev":s.st_dev,"inode":s.st_ino,"controllerSHA256":digest(plain(helper/"eng/scratch/zero-byte-101/compare.py"))}

def seal_upload(stage,helper):
    expected=ownership(stage,helper)
    marker=plain(stage/"owned.json")
    st=marker.stat()
    need(st.st_uid==os.getuid() and st.st_nlink==1 and stat.S_IMODE(st.st_mode)==0o400 and json_read(marker)==expected,"OWNED_MARKER_MISMATCH")
    receipt=stage/"receipts"
    need(receipt.is_dir() and receipt.resolve()==receipt and not receipt.is_symlink(),"OWNED_RECEIPT_DIR")
    tfms=TFMS
    labels=STEP_LABELS
    allowed={"verdict.json","interrupted-verdict.json"}|{f+"-matrix.json" for f in tfms}
    allowed|={label+suffix for label in labels for suffix in (".log",".command.json",".started.json",".post.json")}
    allowed|={f+"-normal/actual.trx" for f in tfms}
    allowed|={f+"-"+mode+"/"+leaf for f in tfms for mode in ("strict","override") for leaf in ("before.json","hosttrace.txt","results/actual.trx")}
    allowed|={f+"-"+mode+"/after.json" for f in tfms for mode in ("strict","override")}
    directories={f+"-"+mode for f in tfms for mode in ("normal","strict","override")}|{f+"-"+mode+"/results" for f in tfms for mode in ("strict","override")}
    for p in receipt.rglob("*"):
        rel=p.relative_to(receipt).as_posix();s=p.lstat()
        need(not p.is_symlink() and p.resolve()==p and s.st_uid==os.getuid(),"UNSAFE_RECEIPT_PATH")
        if stat.S_ISDIR(s.st_mode):need(rel in directories,"UNEXPECTED_RECEIPT_DIRECTORY")
        else:need(stat.S_ISREG(s.st_mode) and s.st_nlink==1 and rel in allowed and s.st_size<=LOG_MAX,"UNEXPECTED_RECEIPT_FILE")
    if (receipt/"verdict.json").exists():need(not json_read(receipt/"verdict.json").get("noAutomaticRelease",False),"UNRESOLVED_RECEIPT_SESSION")
    for label in labels:
        if (receipt/(label+".started.json")).exists():
            post=plain(receipt/(label+".post.json"))
            need(json_read(post).get("leaderReaped") is True,"UNSEALED_RECEIPT_SESSION")
    need(not competitors(None),"FOREIGN_MANAGED_PROCESS_DURING_SEAL")
    need(ownership(stage,helper)==expected and json_read(plain(marker))==expected,"OWNED_MARKER_CHANGED")
    print("SA101_OWNED_RECEIPTS",flush=True)
    return 0

def main():
    p=argparse.ArgumentParser()
    p.add_argument("--helper",required=True,type=Path)
    p.add_argument("--stage",required=True,type=Path)
    p.add_argument("--sdk",required=True,type=Path)
    p.add_argument("--seal-upload",action="store_true")
    args=p.parse_args()
    helper=args.helper.absolute();stage=args.stage.absolute();sdk=args.sdk.absolute()
    if args.seal_upload:return seal_upload(stage,helper)
    need(helper.resolve()==helper and sdk.resolve()==sdk and stage.parent.resolve()==stage.parent and not stage.exists() and not stage.is_symlink() and stage.parent.stat().st_uid==os.getuid() and os.geteuid()!=0,"FRESH_OWNED_STAGE")
    guard=plain(helper/"eng/scratch/zero-byte-101/VerifiedBlockingDecay.cs").read_bytes()
    need(sha(guard)==GUARD_SHA,"GUARD_PIN")
    for parent in (stage.parent,*stage.parent.parents):
        for n in ("Directory.Build.props","Directory.Build.targets","Directory.Packages.props","global.json","MSBuild.rsp"):
            need(not (parent/n).exists() and not (parent/n).is_symlink(),"FOREIGN_ANCESTOR_BUILD_INPUT")
    stage.mkdir(mode=0o700)
    owner=stage/"owned.json"
    durable_json(owner,ownership(stage,helper))
    owner.chmod(0o400)
    with owner.open("rb") as f:os.fsync(f.fileno())
    sync_directory(stage)
    run=Runner(helper,stage,sdk)
    try:
        _,version=run.run("sdk-version",[run.d,"--version"])
        _,runtimes=run.run("sdk-runtimes",[run.d,"--list-runtimes"])
        need(version.read_text().strip()=="10.0.405" and f"Microsoft.NETCore.App 10.0.16 [{sdk/'shared/Microsoft.NETCore.App'}]" in runtimes.read_text().splitlines(),"PINNED_SDK_RUNTIME")
        allrows={tfm:run_tfm(run,tfm,guard) for tfm in TFMS}
        need(tuple(run.steps)==STEP_SEQUENCE,"COMPLETE_STEP_SEQUENCE")
        cases=[a for v in allrows.values() for a in (v["normal"],v["strict"]["trx"],v["override"]["trx"])]
        need(len({a["runId"] for a in cases})==6 and len({i for a in cases for i in a["executionIds"]})==712,"DISTINCT_SIX_PROCESS_EXECUTIONS")
        need(allrows["net10.0"]["normal"]["identities"]==allrows["netstandard2.1"]["normal"]["identities"],"MATCHED_ORDINARY_TEST_IDENTITIES")
        normal_green=all(v["normal"]["failed"]==0 for v in allrows.values())
        resource(run.s,count=True)
        not_interrupted()
        durable_json(run.r/"verdict.json",{"status":"PASS_DIAGNOSTIC" if normal_green else "HOLD_NORMAL_STRICT_FAILURE",
           "normal":{k:v["normal"] for k,v in allrows.items()},"supplemental":{"strictPassed":2,"effectiveOverrideExpectedReds":2},"steps":run.steps,
           "scope":"same original test logic, ordinary default host retained; no original failure attribution, no project GC policy or native/merge waiver"})
        not_interrupted()
        print("SA101_DUAL_HOST_READY" if normal_green else "SA101_HOLD_NORMAL_STRICT_FAILURE",flush=True)
        return 0 if normal_green else 1
    except BaseException as e:
        code=str(e) if isinstance(e,Hold) else type(e).__name__
        if (run.r/"verdict.json").exists():
            old=json_read(run.r/"verdict.json")
            if old["status"]=="PASS_DIAGNOSTIC":
                (run.r/"verdict.json").rename(run.r/"interrupted-verdict.json")
                durable_json(run.r/"verdict.json",{"status":"HOLD","reason":code,"steps":run.steps})
        else:durable_json(run.r/"verdict.json",{"status":"HOLD","reason":code,"steps":run.steps})
        print("SA101_HOLD "+code,flush=True)
        return 1

if __name__=="__main__":
    for sig in (signal.SIGINT,signal.SIGTERM):signal.signal(sig,interrupt)
    try:sys.exit(main())
    except Hold as e:
        print("SA101_HOLD "+str(e),flush=True)
        sys.exit(1)
