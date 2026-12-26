import os
from pathlib import Path


def check_assets(directory, assemblies=(), generated=()):
    legacy = {name.casefold() + ".dll" for name in assemblies}
    errors = []
    for package in sorted(directory.glob("com.sa.*")):
        if not package.is_dir():
            continue
        for folder, children, files in os.walk(package):
            children[:] = sorted(name for name in children if not name.startswith(".")
                                 and not name.endswith("~") and name not in ("Library", "PackageCache", "CVS"))
            for name in sorted(files):
                if name.startswith(".") or name.endswith("~"):
                    continue
                path = Path(folder) / name
                key = name.removesuffix(".meta").casefold()
                if key in legacy or (key.startswith("sa.inbetween.") and key.endswith(".dll")):
                    errors.append(f"Remove legacy portable plugin: {path}")
                elif name.endswith(".meta") and path not in generated and not path.with_suffix("").exists():
                    errors.append(f"Orphan Unity metadata: {path}")
    if errors:
        raise SystemExit("\n".join(errors))
