import argparse
import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT.parent / "eng"))
from unity_assets import check_assets, mirror_files

PACKAGE = ROOT / "unity/com.sa.inbetween"
OUTPUT = PACKAGE
LAYERS = ("Soma", "Contract", "Engine", "Generators")


def generate():
    dependencies = {}
    for layer in LAYERS:
        name = "SA.Inbetween." + layer
        source = ROOT / "src" / name
        project = ET.parse(source / (name + ".csproj"))
        references = [Path(node.attrib["Include"]).stem for node in project.iter("ProjectReference")]
        dependencies[name] = sorted(set(references).union(*(dependencies[ref] for ref in references)))
        friends = [node.attrib["Include"] for node in project.iter("InternalsVisibleTo")]
        assembly = dict(name=name, references=dependencies[name], overrideReferences=True,
                        precompiledReferences=[], noEngineReferences=True, autoReferenced=True)
        folder = Path(name)
        yield folder / (name + ".asmdef"), json.dumps(assembly, indent=2) + "\n"
        if friends:
            yield folder / "AssemblyInfo.cs", "".join(
                f'[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("{friend}")]\n'
                for friend in friends)
        yield folder / "csc.rsp", "-langversion:10.0\n-nullable:enable\n"
        yield folder / "IsExternalInit.cs", (ROOT / "build/IsExternalInit.cs").read_text()
        for path in sorted(source.rglob("*.cs")):
            relative = path.relative_to(source)
            if relative.parts[0] not in ("bin", "obj"):
                yield folder / relative, path.read_text()


def sync(check):
    expected = dict(generate())
    check_assets(ROOT / "unity", generated={OUTPUT / path for path in expected}, require_meta=False)
    actual = {p.relative_to(OUTPUT) for layer in LAYERS for p in mirror_files(OUTPUT / ("SA.Inbetween." + layer)) if p.suffix != ".meta"}
    errors = []
    for path, content in expected.items():
        target = OUTPUT / path
        if path in actual and target.read_bytes() == content.encode():
            continue
        if check:
            errors.append(f"{'changed' if path in actual else 'missing'}: {path.as_posix()}")
        else:
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(content.encode())
    for path in sorted(actual - expected.keys()):
        if check or path.suffix not in (".cs", ".asmdef", ".rsp"):
            errors.append(f"extra: {path.as_posix()}")
        else:
            (OUTPUT / path).unlink()
    if errors:
        raise SystemExit("\n".join(errors))
    check_assets(ROOT / "unity")
    print(f"SA Inbetween: {len(expected)} portable files match")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--check", action="store_true")
    sync(parser.parse_args().check)
