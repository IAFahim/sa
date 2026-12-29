import argparse
import hashlib
import json
from pathlib import Path
from xml.etree import ElementTree

from unity_assets import check_assets, mirror_files

root = Path(__file__).resolve().parents[1]
bridge = Path("packages/com.sa.motion.unity")
reactions = Path("packages/com.sa.unity.reactions")
assemblies = {
    "SA.Motion": bridge,
    "SA.Animation": bridge,
    "SA.Animation.Content": bridge,
    "SA.Shape": bridge,
    "SA.Soma": bridge,
    "SA.Humanoid": reactions,
    "SA.Balance": reactions,
    "SA.Balance.Abstractions": reactions,
    "SA.Balance.Arms": reactions,
}
fixture = bridge / "SA.Motion.Unity.Tests/Resources/SA.Motion/PackageSmoke.json"


def sources(name):
    directory = root / "src" / name
    paths = sorted(directory.rglob("*.cs"), key=Path.as_posix)
    files = {path.relative_to(directory): path.read_bytes() for path in paths
             if not {"bin", "obj"}.intersection(path.relative_to(directory).parts)}
    if not files:
        raise SystemExit(f"Missing portable source for {name}")
    return files


def digest(files):
    sha = hashlib.sha256()
    for path, data in files.items():
        sha.update(path.as_posix().encode() + b"\0")
        sha.update(len(data).to_bytes(8, "little"))
        sha.update(data)
    return sha.hexdigest()


def dependencies(name):
    directory = root / "src" / name
    project = ElementTree.parse(directory / (name + ".csproj"))
    references = set()
    for item in project.iter("ProjectReference"):
        dependency = Path(item.attrib["Include"]).stem
        references.add(dependency)
        references.update(dependencies(dependency))
    return sorted(references)


def mirror(name, package):
    directory = package / name
    files = sources(name)
    references = dependencies(name)
    definition = dict(name=name, rootNamespace=name, references=references, allowUnsafeCode=True,
                      overrideReferences=True, precompiledReferences=[], autoReferenced=False, noEngineReferences=True)
    identity = digest(files)
    if Path("SourceIdentity.g.cs") in files:
        raise SystemExit(f"SourceIdentity.g.cs is reserved for the Unity source stamp in {name}")
    files[Path(name + ".asmdef")] = (json.dumps(definition, indent=2) + "\n").encode()
    files[Path("csc.rsp")] = b"-langversion:latest\n-nullable:enable\n"
    if name == "SA.Motion":
        files[Path("SourceIdentity.g.cs")] = (
            'namespace SA.Motion\n{\n    public static class SourceIdentity\n    {\n'
            f'        public static string Sha256 => "{identity}";\n    }}\n}}\n').encode()
    expected = {directory / path: data for path, data in files.items()}
    return expected, identity


def sync(check):
    expected = {}
    owned = set()
    identities = {}
    for name, package in assemblies.items():
        files, identities[name] = mirror(name, package)
        expected.update(files)
        directory = package / name
        owned.update(path.relative_to(root) for path in mirror_files(root / directory) if path.suffix != ".meta")
    for package in (bridge, reactions):
        manifest = {name: sha for name, sha in identities.items() if assemblies[name] == package}
        expected[package / "artifact.json"] = (json.dumps(dict(format="source", assemblies=manifest), indent=2) + "\n").encode()
    expected[bridge / "Plugins/SA.Motion.LICENSE.txt"] = (root / "LICENSE").read_bytes()
    golden = json.loads((root / fixture).read_bytes())
    golden = {key: golden[key] for key in ("Version", "Scalar", "Position", "Rotation", "Scale")}
    golden["Sha256"] = identities["SA.Motion"]
    expected[fixture] = (json.dumps(golden, indent=2) + "\n").encode()
    check_assets(root / "packages", assemblies, {root / path for path in expected}, require_meta=False)
    check_assets(root / "inbetween/unity", assemblies)
    problems = []
    for path, data in sorted(expected.items()):
        target = root / path
        if target.is_file() and target.read_bytes() == data:
            continue
        if check:
            problems.append(str(path))
        else:
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(data)
    for path in sorted(owned - expected.keys()):
        if check:
            problems.append("unexpected " + str(path))
        else:
            (root / path).unlink()
    if problems:
        raise SystemExit("Unity source drift. Run tools/sync-unity.sh\n" + "\n".join(problems))
    check_assets(root / "packages", assemblies)
    print(f"Unity source: {len(assemblies)} assemblies, {sum(p.suffix == '.cs' for p in expected) - 1} mirrored files")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--check", action="store_true")
    sync(parser.parse_args().check)
