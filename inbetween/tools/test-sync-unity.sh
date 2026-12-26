#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
tools/sync-unity.sh --check
mkdir -p obj
scratch="$(mktemp -d "$PWD"/obj/sync-unity.XXXXXXXX)"
trap 'rm -rf "$scratch"' EXIT
mkdir -p "$scratch"/{eng,inbetween/tools,inbetween/src,inbetween/build}
cp ../eng/unity_assets.py "$scratch/eng/"
work="$scratch/inbetween"
cp tools/{sync-unity.sh,unity_source.py} "$work/tools/"
cp build/IsExternalInit.cs "$work/build/"
for layer in Soma Contract Engine Generators; do
    project="src/SA.Inbetween.$layer"
    mkdir -p "$work/$project"
    cp "$project"/*.cs "$project"/*.csproj "$work/$project/"
done
mkdir -p "$work/unity/com.sa.inbetween"
cp -R unity/com.sa.inbetween/Runtime unity/com.sa.inbetween/Runtime.meta "$work/unity/com.sa.inbetween/"
cd "$work"
tools/sync-unity.sh
output=unity/com.sa.inbetween/Runtime/Portable
expect_drift() {
    if tools/sync-unity.sh --check >log 2>&1; then
        exit 1
    fi
    tr -d '\r' <log | grep -Fx "$1"
    tools/sync-unity.sh
    tools/sync-unity.sh --check
}
rm "$output/Soma/Block.cs"
expect_drift "missing: Soma/Block.cs"
touch "$output/Extra.cs"
expect_drift "extra: Extra.cs"
printf '\n' >> "$output/Engine/Kernels.cs"
expect_drift "changed: Engine/Kernels.cs"
printf '\n' >> src/SA.Inbetween.Contract/Wire.cs
expect_drift "changed: Contract/Wire.cs"
diff -r --exclude='*.meta' --exclude=Wire.cs "$output" "../../../unity/com.sa.inbetween/Runtime/Portable"
cmp src/SA.Inbetween.Contract/Wire.cs "$output/Contract/Wire.cs"

native_root="$("${SA_VERIFY_PYTHON:-python3}" -c 'from pathlib import Path; print(Path.cwd().resolve().as_posix(), end="")')"
expect_metadata_failure() {
    if tools/sync-unity.sh "$@" >log 2>&1; then
        exit 1
    fi
    tr '\\' '/' <log | tr -d '\r' | grep -Fx "Missing Unity metadata: $native_root/$missing"
}
for missing in "$output/Engine/Kernels.cs.meta" "$output/Soma.meta"; do
    mv "$missing" saved
    expect_metadata_failure --check
    expect_metadata_failure
    mv saved "$missing"
done
touch src/SA.Inbetween.Engine/ReviewProbe.cs
missing="$output/Engine/ReviewProbe.cs.meta"
expect_metadata_failure
expect_metadata_failure --check
rm src/SA.Inbetween.Engine/ReviewProbe.cs "$output/Engine/ReviewProbe.cs"
tools/sync-unity.sh --check

plugins=unity/com.sa.inbetween/Plugins
mkdir -p "$plugins"
touch "$plugins/SA.Inbetween.Engine.dll" "$plugins/SHA256SUMS.meta"
if tools/sync-unity.sh --check >log 2>&1; then
    exit 1
fi
tr '\\' '/' <log | tr -d '\r' >normalized
grep -Fx "Remove legacy portable plugin: $native_root/$plugins/SA.Inbetween.Engine.dll" normalized
grep -Fx "Orphan Unity metadata: $native_root/$plugins/SHA256SUMS.meta" normalized
