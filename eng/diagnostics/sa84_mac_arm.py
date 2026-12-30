import hashlib
import json
import os
import pathlib
import platform
import re
import shutil
import signal
import subprocess
import time
import xml.etree.ElementTree as ET

ROOT = pathlib.Path(os.environ["GITHUB_WORKSPACE"]).resolve()
TEMP = pathlib.Path(os.environ["RUNNER_TEMP"]).resolve()
OUT = TEMP / "sa84-diagnostic-receipts"
WORK = TEMP / "sa84-diagnostic-work"
SDK = TEMP / "sa84-sdk"
DOTNET = SDK / "dotnet"
STOCK = ROOT / "stock"
CANDIDATE = ROOT / "candidate"
VALIDATION = ROOT / "validation"
STOCK_HEAD = "6e571bcd0068124f8fb3ec06856c189214c4587a"
STOCK_TREE = "44633f53dba575b6bce3990156d0ae9c1bd77a8c"
CANDIDATE_HEAD = "eaf7ec144fd7e85e38da586b84df237347b09e43"
CANDIDATE_TREE = "f9a0e7c2951708ce9c95381fb5b78d4752ea7cb0"
BRANCH = "refs/heads/dot/sa84-mac-arm-allocation"
PROJECT_DIR = pathlib.Path("tests/SA.Animation.Tests")
PROJECT = PROJECT_DIR / "SA.Animation.Tests.csproj"
OUTPUT = PROJECT_DIR / "bin/Release/net10.0"
ORIGINAL = PROJECT_DIR / "SegmentKeysTests.cs"
DIAGNOSTIC = PROJECT_DIR / "WarmSampleManyPhaseDiagnostic.cs"
FIXTURE = VALIDATION / "eng/diagnostics/sa84_warm_sample_many.cs.txt"
LIBS = ("SA.Animation", "SA.Animation.Content", "SA.Motion", "SA.Shape")
PRODUCTS = {name + ext for name in LIBS for ext in (".dll", ".pdb")}
SUBSTITUTED = {name + ext for name in ("SA.Animation", "SA.Animation.Content", "SA.Shape") for ext in (".dll", ".pdb")}
COMMON_MOTION = {"SA.Motion.dll", "SA.Motion.pdb"}
UNCHANGED_INPUTS = {
    "src/SA.Motion": "5f9e252113b9c2d23164abc7c035923f7a4b07d6",
    "src/SA.Shape": "d1ac5f86adca5b43ca84198263a370c3b4748516",
    "src/SA.Animation.Content": "c1e4440891bebc7aed7785f9c236982360bc8882",
    "src/Directory.Build.props": "298d5c5e0c0bbaaf8b306d6954421e746c4d299c",
    "Directory.Build.props": "099b9ffb25cb64e3963c4274b9540e529ba28957",
    "Directory.Build.targets": "c5d91d57e8d6356c5277e21c42a625c799aa9815",
    "tests/SA.Animation.Tests/packages.lock.json": "c177c5e06aeff7b35e4670448c01088e8ecb7ad2",
    "tests/SA.Animation.Tests/SA.Animation.Tests.csproj": "056341319c61685ee8b77efb131def741caf8b7a",
    "src/SA.Animation/SA.Animation.csproj": "8c2f17e44ab8045d83e40d034a3880513de7e398",
}
TEST = "SA.Animation.Tests.dll"
TARGET = "SA.Animation.Tests.SegmentKeysTests.WarmSampleManyAllocatesNothing"
DIAG = "SA.Animation.Tests.WarmSampleManyPhaseDiagnostic.CaptureExactWarmWindowDeltas"
EXPECTED_STOCK = {f"SA.Animation.Tests.SharedRetargetTests.AFiniteNegativeSubnormalSeekKeepsThePreviousLoopCycle(duration: {n})" for n in (2, 3, 20, 60, 3600)}
BRANCH_PATHS = {
    ".github/workflows/ci.yml",
    ".github/workflows/inbetween.yml",
    "eng/diagnostics/sa84_mac_arm.py",
    "eng/diagnostics/sa84_warm_sample_many.cs.txt",
}
GIB = 1024 ** 3
MIN_FREE = 3 * GIB
STAGE_CAP = 4 * GIB


def require(value, reason):
    if not value:
        raise RuntimeError(reason)


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def git(repo, *args):
    return subprocess.check_output(["git", "-C", str(repo), *args], text=True).strip()


def log_line(text):
    print(text, flush=True)
    with (OUT / "harness.log").open("a", encoding="utf-8") as handle:
        handle.write(text + "\n")


def write_json(name, data):
    (OUT / name).write_text(json.dumps(data, indent=2, sort_keys=True) + "\n", encoding="utf-8")


def stage_bytes():
    paths = (STOCK, CANDIDATE, VALIDATION, WORK, SDK, OUT)
    total = 0
    for path in paths:
        if path.exists():
            total += int(subprocess.check_output(["du", "-sk", str(path)], text=True).split()[0]) * 1024
    return total


def capacity(label):
    free = shutil.disk_usage(TEMP).free
    size = stage_bytes()
    log_line(f"capacity {label}: free={free} stage={size}")
    require(free >= MIN_FREE and size <= STAGE_CAP, f"resource guard: {label}")


def stop_process(proc):
    if proc.poll() is not None:
        return
    try:
        os.killpg(proc.pid, signal.SIGTERM)
    except ProcessLookupError:
        return
    try:
        proc.wait(timeout=10)
    except subprocess.TimeoutExpired:
        try:
            os.killpg(proc.pid, signal.SIGKILL)
        except ProcessLookupError:
            pass
        proc.wait()


def run_process(label, args, cwd, env, seconds=360):
    capacity(label + " before")
    command = [str(x) for x in args]
    log_line(f"{label}: cwd={cwd} argv={json.dumps(command)}")
    start = time.monotonic()
    with (OUT / (label + ".log")).open("wb") as handle:
        proc = subprocess.Popen(command, cwd=cwd, env=env, stdout=handle, stderr=subprocess.STDOUT, start_new_session=True)
        try:
            last_size = start
            while proc.poll() is None:
                now = time.monotonic()
                require(now - start < seconds, f"timeout: {label}")
                require(shutil.disk_usage(TEMP).free >= MIN_FREE, f"disk reserve: {label}")
                if now - last_size >= 15:
                    require(stage_bytes() <= STAGE_CAP, f"stage cap: {label}")
                    last_size = now
                time.sleep(1)
            code = proc.returncode
        finally:
            stop_process(proc)
    capacity(label + " after")
    log_line(f"{label}: exit={code} seconds={time.monotonic() - start:.3f}")
    return code


def environment(repo):
    env = os.environ.copy()
    scratch = repo / "artifacts/tmp"
    nuget = repo / "artifacts/nuget"
    scratch.mkdir(parents=True, exist_ok=True)
    nuget.mkdir(parents=True, exist_ok=True)
    env.update(TMPDIR=str(scratch), NUGET_PACKAGES=str(nuget), DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER="1")
    return env


def pristine(repo, commit, tree):
    require(git(repo, "rev-parse", "HEAD") == commit, f"wrong head {repo}")
    require(git(repo, "rev-parse", "HEAD^{tree}") == tree, f"wrong tree {repo}")
    require(not git(repo, "status", "--porcelain", "--untracked-files=all"), f"unexpected tracked or untracked changes before build {repo}")


def preflight():
    require(os.environ["GITHUB_EVENT_NAME"] == "push" and os.environ["GITHUB_REF"] == BRANCH, "wrong event")
    require(os.environ["GITHUB_REPOSITORY"].lower() == "iafahim/sa", "wrong repository")
    require(os.environ["RUNNER_OS"] == "macOS" and os.environ["RUNNER_ARCH"] == "ARM64" and platform.machine() == "arm64", "not mac ARM64")
    require(os.environ.get("ImageVersion") == "20261215.0569.1" and subprocess.check_output(["sw_vers", "-productVersion"], text=True).strip() == "26.7.3" and subprocess.check_output(["sw_vers", "-buildVersion"], text=True).strip() == "25G342", "historical runner image/OS not matched")
    require(pathlib.Path(shutil.which("dotnet") or "").resolve() == DOTNET.resolve() and DOTNET.is_file(), "wrong isolated dotnet executable")
    require(pathlib.Path(os.environ["DOTNET_ROOT"]).resolve() == SDK.resolve(), "wrong DOTNET_ROOT")
    forbidden = ("TieredCompilation", "TieredPGO", "TC_QuickJit", "TC_QuickJitForLoops", "ReadyToRun", "JITMinOpts", "EnableHWIntrinsic", "JitStress", "JitStressRegs")
    for name in forbidden:
        require(not any(prefix + name in os.environ for prefix in ("DOTNET_", "COMPlus_")), "unexpected runtime knob: " + name)
    for name in ("DOTNET_ROLL_FORWARD", "DOTNET_ROLL_FORWARD_TO_PRERELEASE", "DOTNET_ROLL_FORWARD_ON_NO_CANDIDATE_FX", "DOTNET_ADDITIONAL_DEPS", "DOTNET_SHARED_STORE", "DOTNET_STARTUP_HOOKS", "CORECLR_ENABLE_PROFILING", "COR_ENABLE_PROFILING", "DOTNET_EnableEventPipe"):
        require(name not in os.environ, "unexpected runtime selection or profiling setting: " + name)
    pristine(STOCK, STOCK_HEAD, STOCK_TREE)
    pristine(CANDIDATE, CANDIDATE_HEAD, CANDIDATE_TREE)
    require(git(VALIDATION, "rev-parse", "HEAD") == os.environ["GITHUB_SHA"], "wrong validation head")
    require(git(VALIDATION, "rev-parse", "HEAD^") == STOCK_HEAD, "wrong validation parent")
    require(set(git(VALIDATION, "diff", "--name-only", STOCK_HEAD, "HEAD").splitlines()) == BRANCH_PATHS, "unexpected validation paths")
    require(not git(VALIDATION, "status", "--porcelain", "--untracked-files=no"), "dirty validation")
    for repo in (STOCK, CANDIDATE):
        require(all(git(repo, "rev-parse", "HEAD:" + path) == fingerprint for path, fingerprint in UNCHANGED_INPUTS.items()), "neutral/dependent source or build input changed")
        require(git(repo, "hash-object", str(ORIGINAL)) == "c64a3f45b388d2a4b83beb094b9e89e16f4afcb9", "strict fixture changed")
        require(git(repo, "hash-object", "global.json") == "f3e8020d097667b57900f47affb3440e22f9ad08", "global.json changed")
        version = subprocess.check_output([str(DOTNET), "--version"], cwd=repo, text=True).strip()
        require(version == "10.0.401", f"wrong SDK {version}")
    info = subprocess.check_output([str(DOTNET), "--info"], cwd=CANDIDATE, text=True)
    host = info.split("Host:", 1)[1].split(".NET SDKs installed:", 1)[0] if "Host:" in info else ""
    require(re.search(r"^\s*Version:\s*10\.0\.16\s*$", host, re.M) and re.search(r"^\s*Architecture:\s*arm64\s*$", host, re.M), "incorrect dotnet host runtime or architecture")
    sdks = subprocess.check_output([str(DOTNET), "--list-sdks"], text=True)
    runtimes = subprocess.check_output([str(DOTNET), "--list-runtimes"], text=True)
    (OUT / "runtime.txt").write_text(info + "\n" + sdks + "\n" + runtimes, encoding="utf-8")
    core = [re.fullmatch(r"Microsoft\.NETCore\.App 10\.0\.(\d+) \[(.+)\]", line) for line in runtimes.splitlines() if line.startswith("Microsoft.NETCore.App 10.0.")]
    framework_root = SDK / "shared/Microsoft.NETCore.App"
    require(core and all(match is not None and pathlib.Path(match.group(2)).resolve() == framework_root.resolve() for match in core), "runtime path or version format mismatch")
    apps = [int(match.group(1)) for match in core]
    require(max(apps) == 16 and (framework_root / "10.0.16").is_dir(), "actual installed runtime does not resolve to exact 10.0.16")
    write_json("inputs.json", {"validation_head": git(VALIDATION, "rev-parse", "HEAD"), "validation_tree": git(VALIDATION, "rev-parse", "HEAD^{tree}"), "stock": [STOCK_HEAD, STOCK_TREE], "candidate": [CANDIDATE_HEAD, CANDIDATE_TREE], "fixture_sha256": sha(FIXTURE), "original_test_sha256": sha(CANDIDATE / ORIGINAL), "image": os.environ.get("ImageOS"), "image_version": os.environ.get("ImageVersion"), "runtime_versions": apps, "historical_os": ["26.7.3", "25G342"], "unchanged_input_objects": UNCHANGED_INPUTS})
    capacity("preflight")


def build(repo, label, restore):
    env = environment(repo)
    if restore:
        require((repo / PROJECT_DIR / "packages.lock.json").is_file(), "missing lock file")
        result = run_process(label + "-restore", [DOTNET, "restore", str(PROJECT), "--force", "--locked-mode", "-p:SaLibraryFramework=netstandard2.1"], repo, env)
        require(result == 0, f"restore failed {label}")
    result = run_process(label + "-build", [DOTNET, "build", str(PROJECT), "--configuration", "Release", "--no-restore", "--disable-build-servers", "-m:1", "-p:UseSharedCompilation=false", "-p:SaLibraryFramework=netstandard2.1"], repo, env)
    require(result == 0, f"build failed {label}")
    build_log = (OUT / (label + "-build.log")).read_text(encoding="utf-8", errors="replace")
    require(re.search(r"\b0 Warning\(s\)", build_log) and re.search(r"\b0 Error\(s\)", build_log), f"no clean build receipt {label}")
    expected_untracked = "?? " + str(DIAGNOSTIC) if label == "diagnostic" else ""
    require(git(repo, "status", "--porcelain", "--untracked-files=all") == expected_untracked, f"unexpected tracked or untracked changes after build {repo}")
    result_dir = repo / OUTPUT
    require(result_dir.is_dir(), "missing test output")
    actual_product_names = {p.name for p in result_dir.glob("SA.*.dll") if p.name != TEST}
    require(actual_product_names == {name + ".dll" for name in LIBS}, f"unexpected product assembly set {actual_product_names}")
    hashes = {}
    for name in LIBS:
        for ext in (".dll", ".pdb"):
            filename = name + ext
            producer = repo / "src" / name / "bin/Release/netstandard2.1" / filename
            actual = result_dir / filename
            require(producer.is_file() and actual.is_file() and sha(producer) == sha(actual), f"source-built NS output mismatch {label} {filename}")
            hashes[filename] = sha(actual)
    require((result_dir / TEST).is_file(), "missing candidate test library")
    runtime = json.loads((result_dir / "SA.Animation.Tests.runtimeconfig.json").read_text())["runtimeOptions"]
    require(runtime["tfm"] == "net10.0" and runtime["framework"] == {"name": "Microsoft.NETCore.App", "version": "10.0.0"} and "rollForward" not in runtime, "changed test host runtimeconfig")
    deps = json.loads((result_dir / "SA.Animation.Tests.deps.json").read_text())
    require(deps["runtimeTarget"]["name"] == ".NETCoreApp,Version=v10.0", "wrong test runtime target")
    write_json(label + "-build-identity.json", {"products": hashes, "test": sha(result_dir / TEST), "test_runtimeconfig": runtime, "deps_sha256": sha(result_dir / "SA.Animation.Tests.deps.json"), "source_commit": git(repo, "rev-parse", "HEAD"), "source_tree": git(repo, "rev-parse", "HEAD^{tree}")})
    return hashes


def manifest(directory):
    return {str(p.relative_to(directory)): sha(p) for p in sorted(directory.rglob("*")) if p.is_file()}


def pair_outputs(label, candidate_products, stock_products):
    baseline = CANDIDATE / OUTPUT
    original = manifest(baseline)
    pair = {}
    for variant in ("A", "B"):
        hashes = dict(candidate_products)
        if variant == "A":
            hashes.update({file: stock_products[file] for file in SUBSTITUTED})
        destination = WORK / f"{label}-{variant}"
        shutil.copytree(baseline, destination)
        if variant == "A":
            for file in SUBSTITUTED:
                shutil.copy2(STOCK / OUTPUT / file, destination / file)
        actual = manifest(destination)
        require(set(original) == set(actual), f"unexpected output files {label}-{variant}")
        changed = {name for name in original if original[name] != actual[name]}
        require(changed <= SUBSTITUTED, f"changed test host or common Motion dependency {label}-{variant}: {changed}")
        require(all(actual[name] == hashes[name] for name in PRODUCTS), f"wrong product byte identity {label}-{variant}")
        if variant == "B":
            require(not changed, "candidate output copied differently")
        write_json(f"{label}-{variant}-manifest.json", actual)
        pair[variant] = destination
    require(sha(pair["A"] / TEST) == sha(pair["B"] / TEST), "test host differs between compared arms")
    return pair


def test_error(case):
    return case.findtext(".//{*}ErrorInfo/{*}Message", "")


def strict_bytes(case):
    if case.get("outcome") == "Passed":
        return 0
    text = test_error(case)
    actual = re.search(r"Actual:\s*([\d,]+)", text)
    require(re.search(r"Expected:\s*0(?:\D|$)", text) and actual, "strict target failed with a non-allocation assertion")
    value = int(actual.group(1).replace(",", ""))
    require(value > 0, "unexpected strict failure value")
    return value


def diagnostic_receipt(case, directory, allocated_from_result):
    output = case.findtext(".//{*}Output/{*}StdOut", "")
    require(output, "missing diagnostic test output")
    rows = [line[line.index("SA84|"):].strip().split("|") for line in output.splitlines() if "SA84|" in line]
    frames = [r for r in rows if len(r) > 1 and r[1] == "frame"]
    require(len(frames) == 60 and all(len(r) == 6 for r in frames), "missing or malformed frame receipt")
    parsed = [(int(r[2]), int(r[3]), int(r[4]), int(r[5])) for r in frames]
    require([r[0] for r in parsed] == list(range(200, 260)) and all(r[1] >= 0 and r[2] >= 0 and r[3] == 0 for r in parsed), "invalid diagnostic frame results")
    def one(kind, length):
        matches = [r for r in rows if len(r) > 1 and r[1] == kind]
        require(len(matches) == 1 and len(matches[0]) == length, f"missing or malformed {kind}")
        return matches[0]
    aggregate = one("aggregate", 6)
    total, fill, calls, residual = map(int, aggregate[2:])
    require(total == allocated_from_result and fill == sum(r[1] for r in parsed) and calls == sum(r[2] for r in parsed) and residual == total - fill - calls and residual >= 0, "inconsistent allocation delta or residual")
    runtime = one("runtime", 9)
    require(runtime[2] == "10.0.16" and runtime[3] == "Arm64" and runtime[4] == runtime[5] and int(runtime[7]) >= int(runtime[6]) and int(runtime[8]) > 0, "wrong actual test-runtime/thread receipt")
    digest = one("digest", 3)[2]
    require(re.fullmatch("[0-9a-f]{64}", digest), "missing pose digest")
    assemblies = [r for r in rows if len(r) > 1 and r[1] == "assembly"]
    expected = {"SA.Animation": ".NETStandard,Version=v2.1", "SA.Animation.Content": ".NETStandard,Version=v2.1", "SA.Motion": ".NETStandard,Version=v2.1", "SA.Animation.Tests": ".NETCoreApp,Version=v10.0"}
    unloaded = [r for r in rows if len(r) > 1 and r[1] == "not-loaded"]
    shape_loaded = any(r[2] == "SA.Shape" for r in assemblies if len(r) >= 3)
    if shape_loaded:
        expected["SA.Shape"] = ".NETStandard,Version=v2.1"
        require(not unloaded, "conflicting Shape loaded state")
    else:
        require(unloaded == [["SA84", "not-loaded", "SA.Shape"]], "missing explicit Shape not-loaded receipt")
    require(len(assemblies) == len(expected) and all(len(r) == 6 for r in assemblies) and {r[2] for r in assemblies} == set(expected), "incomplete actual loaded identity receipt")
    for row in assemblies:
        name, tfm, fingerprint, location = row[2:]
        path = directory / (name + ".dll")
        require(tfm == expected[name] and pathlib.Path(location).resolve() == path.resolve() and fingerprint == sha(path), f"actual loaded identity mismatch {name}")
    return {"total": total, "fill": fill, "sample_many": calls, "residual": residual, "frames": parsed, "digest": digest, "runtime": runtime[2:], "assemblies": assemblies, "shape_loaded": shape_loaded}


def run_suite(label, variant, directory, diagnostic):
    trx = OUT / (label + ".trx")
    result = run_process(label, [DOTNET, "vstest", directory / TEST, f"/Logger:trx;LogFileName={trx.name}", f"/ResultsDirectory:{OUT}", "/Logger:console;Verbosity=normal"], directory, environment(CANDIDATE), seconds=240)
    require(trx.is_file(), f"missing TRX {label}")
    document = ET.parse(trx)
    cases = document.findall(".//{*}UnitTestResult")
    expected_count = 365 if diagnostic else 364
    names = [c.get("testName") for c in cases]
    require(len(cases) == expected_count and len(set(names)) == expected_count and all(c.get("outcome") in ("Passed", "Failed") for c in cases), f"missing/extra/skipped tests {label}")
    require(TARGET in names and ((DIAG in names) == diagnostic), "strict/diagnostic test not as planned")
    failed = {c.get("testName") for c in cases if c.get("outcome") == "Failed"}
    counters = document.find(".//{*}ResultSummary/{*}Counters")
    require(counters is not None and int(counters.get("total", "-1")) == expected_count and int(counters.get("executed", "-1")) == expected_count and int(counters.get("passed", "-1")) == expected_count - len(failed) and int(counters.get("failed", "-1")) == len(failed) and int(counters.get("notExecuted", "-1")) == 0 and all(int(counters.get(key, "-1")) == 0 for key in ("error", "timeout", "aborted", "inconclusive", "notRunnable")), "TRX counters do not match named outcomes")
    expected = EXPECTED_STOCK if variant == "A" else set()
    targets = {TARGET, DIAG} if diagnostic else {TARGET}
    require(result == (1 if failed else 0), f"unexpected VSTest exit {label}")
    basic = {"label": label, "variant": variant, "diagnostic": diagnostic, "cases": sorted(names), "failures": sorted(failed), "trx_counters": dict(counters.attrib), "original_strict_bytes": None, "trx_sha256": sha(trx), "test_sha256": sha(directory / TEST), "product_sha256": {name: sha(directory / name) for name in sorted(PRODUCTS)}}
    write_json(label + "-result.json", basic)
    require(expected <= failed and failed <= expected | targets, f"unexpected result; preserve raw receipt {label}: {sorted(failed)}")
    basic["original_strict_bytes"] = strict_bytes(next(c for c in cases if c.get("testName") == TARGET))
    if diagnostic:
        target = next(c for c in cases if c.get("testName") == DIAG)
        basic["instrumented"] = diagnostic_receipt(target, directory, strict_bytes(target))
    write_json(label + "-result.json", basic)
    log_line(f"{label}: expected stock red={len(expected)} strict_original_bytes={basic['original_strict_bytes']} instrumented_bytes={basic.get('instrumented', {}).get('total')}")
    return basic


def main():
    OUT.mkdir(exist_ok=True)
    WORK.mkdir(exist_ok=False)
    preflight()
    stock_products = build(STOCK, "stock", True)
    candidate_products = build(CANDIDATE, "candidate", True)
    require(stock_products["SA.Animation.dll"] != candidate_products["SA.Animation.dll"], "candidate and stock Animation same bytes")
    write_json("neutral-provenance.json", {"policy": "common candidate Motion; source/tree/props/lock equal; clean distinct commits may alter assembly informational version and SourceLink; dependent Shape is actual compared product", "stock_built_motion": {name: stock_products[name] for name in sorted(COMMON_MOTION)}, "candidate_common_motion": {name: candidate_products[name] for name in sorted(COMMON_MOTION)}, "stock_built_shape": {name: stock_products[name] for name in sorted(SUBSTITUTED) if name.startswith("SA.Shape")}, "candidate_built_shape": {name: candidate_products[name] for name in sorted(SUBSTITUTED) if name.startswith("SA.Shape")}})
    original_pair = pair_outputs("original", candidate_products, stock_products)
    orig_a = run_suite("original-A", "A", original_pair["A"], False)
    orig_b = run_suite("original-B", "B", original_pair["B"], False)
    require(orig_a["cases"] == orig_b["cases"], "original case denominators differ")
    require(not (CANDIDATE / DIAGNOSTIC).exists(), "unexpected existing diagnostic fixture")
    shutil.copy2(FIXTURE, CANDIDATE / DIAGNOSTIC)
    require(sha(FIXTURE) == sha(CANDIDATE / DIAGNOSTIC), "diagnostic fixture copy differs")
    require(git(CANDIDATE, "hash-object", str(ORIGINAL)) == "c64a3f45b388d2a4b83beb094b9e89e16f4afcb9", "original strict fixture changed")
    diagnostic_products = build(CANDIDATE, "diagnostic", False)
    require(diagnostic_products == candidate_products, "test-only diagnostic changed product binaries")
    diag_pair = pair_outputs("instrumented", diagnostic_products, stock_products)
    diag_b = run_suite("instrumented-B", "B", diag_pair["B"], True)
    diag_a = run_suite("instrumented-A", "A", diag_pair["A"], True)
    require(diag_a["cases"] == diag_b["cases"] and set(diag_a["cases"]) == set(orig_a["cases"]) | {DIAG}, "diagnostic test selection changed")
    require(diag_a["instrumented"]["digest"] == diag_b["instrumented"]["digest"], "different semantic final pose digest")
    require(not git(STOCK, "status", "--porcelain", "--untracked-files=no") and not git(CANDIDATE, "status", "--porcelain", "--untracked-files=no"), "tracked source changed")
    strict_red = any(item["original_strict_bytes"] for item in (orig_a, orig_b, diag_a, diag_b)) or any(item["instrumented"]["total"] for item in (diag_a, diag_b))
    write_json("summary.json", {"status": "STRICT_RED_RETAINED" if strict_red else "INCONCLUSIVE_ZERO_OBSERVED", "qualification": "diagnostic only; never normal CI or native acceptance", "order": ["original-A", "original-B", "instrumented-B", "instrumented-A"], "original_strict": {"A": orig_a["original_strict_bytes"], "B": orig_b["original_strict_bytes"]}, "instrumented_strict": {"A": diag_a["instrumented"]["total"], "B": diag_b["instrumented"]["total"]}, "source_unchanged": True, "motion_policy": "common candidate Motion; exact unchanged neutral source and inputs; actual stock Motion producer hashes retained", "shape_policy": "actual stock and candidate dependent Shape; unchanged source tree verified; loaded or explicitly not loaded after measured diagnostic"})
    log_line("STRICT RED RETAINED; no threshold waiver or cause inferred" if strict_red else "INCONCLUSIVE; no recurrence, no cause, historical red retained")
    return 1 if strict_red else 0


if __name__ == "__main__":
    raise SystemExit(main())
