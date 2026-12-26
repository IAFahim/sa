import hashlib
import json
import os
import subprocess
import zipfile
from xml.etree import ElementTree

from sync_unity import assemblies, bridge, fixture, root, sync

artifacts = root / "artifacts"
feed = artifacts / "packages"
(artifacts / "tmp").mkdir(parents=True, exist_ok=True)
env = dict(os.environ, TMPDIR=str(artifacts / "tmp"), DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER="1")
options = ["--configuration", "Release", "--disable-build-servers", "-m:1", "-p:UseSharedCompilation=false"]


def run(args, capture=False):
    return subprocess.run(["dotnet", *args], cwd=root, env=env, check=True, text=True,
                          stdout=subprocess.PIPE if capture else None)


for name, package in assemblies.items():
    if package != bridge:
        continue
    project = root / "src" / name / (name + ".csproj")
    version = ElementTree.parse(project).findtext("PropertyGroup/Version")
    run(["pack", str(project), *options, "--output", str(feed)])
    with zipfile.ZipFile(feed / f"{name}.{version}.nupkg") as archive:
        for framework in ("netstandard2.1", "net10.0"):
            payload = archive.read(f"lib/{framework}/{name}.dll")
            if name == "SA.Motion" and framework == "net10.0":
                consumed = hashlib.sha256(payload).hexdigest()

cache = artifacts / "smoke-packages" / consumed
smoke = "tests/PackageSmoke/PackageSmoke.csproj"
run(["restore", smoke, "--source", str(feed), "--packages", str(cache), "--no-cache"])
run(["build", smoke, *options, "--no-restore"])
report = json.loads(run(["tests/PackageSmoke/bin/Release/net10.0/PackageSmoke.dll"], capture=True).stdout)
if report["Sha256"] != consumed:
    raise RuntimeError("Local NuGet consumer loaded different DLL bytes")
if any(name.startswith("Unity") for name in report["References"]):
    raise RuntimeError("Portable DLL references Unity")
(artifacts / "package-smoke.json").write_text(json.dumps(report, indent=2) + "\n")
sync(False)
golden = json.loads((root / fixture).read_bytes())
for key in ("Version", "Scalar", "Position", "Rotation", "Scale"):
    if report[key] != golden[key]:
        raise RuntimeError(f"Package consumer disagrees with Unity fixture: {key}")
print(json.dumps({"sha256": consumed, "nugetConsumer": "passed", "source": golden["Sha256"]}))
