import os
import re
from pathlib import Path


def imported(name):
    return not name.startswith(".") and not name.endswith("~")


def generated_project(name):
    return name.casefold().endswith((".gen.csproj", ".gen.props", ".gen.targets"))


def asset_tree(directory):
    for folder, children, files in os.walk(directory):
        children[:] = sorted(name for name in children if imported(name)
                             and name not in ("Library", "PackageCache", "CVS"))
        files = sorted(name for name in files if imported(name) and not generated_project(name))
        yield Path(folder), children, files


def mirror_files(directory):
    for folder, _, files in asset_tree(directory):
        for name in files:
            yield folder / name


def check_assets(directory, assemblies=(), generated=(), require_meta=True):
    legacy = {name.casefold() + ".dll" for name in assemblies}
    errors = []
    for package in sorted(directory.glob("com.sa.*")):
        if not package.is_dir():
            continue
        for folder, children, files in asset_tree(package):
            for name in children + files:
                path = folder / name
                key = name.removesuffix(".meta").casefold()
                if key in legacy or (key.startswith("sa.inbetween.") and key.endswith(".dll")):
                    errors.append(f"Remove legacy portable plugin: {path}")
                elif name.endswith(".meta"):
                    if path in generated:
                        continue
                    asset = path.with_suffix("")
                    if not asset.exists() and asset not in generated:
                        errors.append(f"Orphan Unity metadata: {path}")
                    elif not re.search(rb"^guid: [0-9a-f]{32}\s*$", path.read_bytes(), re.M):
                        errors.append(f"Invalid Unity metadata GUID: {path}")
                elif require_meta:
                    meta = folder / (name + ".meta")
                    if meta not in generated and not meta.is_file():
                        errors.append(f"Missing Unity metadata: {meta}")
    if errors:
        raise SystemExit("\n".join(errors))
