import json

from sync_unity import assemblies, root, sync

sync(True)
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
