import json

from sync_unity import assemblies, root, sync

sync(True)
bridge = "com.sa.motion.unity"
bridge_manifest = root / "packages" / bridge / "package.json"
version = json.loads(bridge_manifest.read_bytes())["version"]
if tuple(map(int, version.split("-", 1)[0].split("."))) < (0, 1, 4):
    raise SystemExit(f"{bridge_manifest}: source assemblies require version 0.1.4 or later")
for directory in (root / "packages", root / "inbetween/unity"):
    for path in directory.glob("*/package.json"):
        dependencies = json.loads(path.read_bytes()).get("dependencies", {})
        if bridge in dependencies and dependencies[bridge] != version:
            raise SystemExit(f"{path}: expected {bridge} {version}, found {dependencies[bridge]}")

for package in ("motion.unity", "unity.reactions", "unity.layers", "unity.tl", "unity.ik"):
    directory = root / "packages" / ("com.sa." + package)
    for path in directory.rglob("*.asmdef"):
        definition = json.loads(path.read_bytes())
        name = definition["name"]
        if name in assemblies:
            canonical = assemblies[name] / "Runtime" / name / (name + ".asmdef")
            if path.relative_to(root) != canonical:
                raise SystemExit(f"Duplicate portable assembly: {path}")
        for dll in definition.get("precompiledReferences", []):
            if dll.removesuffix(".dll") in assemblies:
                raise SystemExit(f"{path}: replace {dll} with an assembly reference")
