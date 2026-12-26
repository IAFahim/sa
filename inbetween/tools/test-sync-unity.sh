#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
tools/sync-unity.sh --check
mkdir -p obj
scratch="$(mktemp -d "$PWD"/obj/sync-unity.XXXXXXXX)"
trap 'rm -rf "$scratch"' EXIT
mkdir -p "$scratch"/{tools,src,build}
cp tools/{sync-unity.sh,unity_source.py} "$scratch/tools/"
cp build/IsExternalInit.cs "$scratch/build/"
for layer in Soma Contract Engine Generators; do
    project="src/SA.Inbetween.$layer"
    mkdir -p "$scratch/$project"
    cp "$project"/*.cs "$project"/*.csproj "$scratch/$project/"
done
cd "$scratch"
tools/sync-unity.sh
output=unity/com.sa.inbetween/Runtime/Portable
expect_drift() {
    if tools/sync-unity.sh --check >log 2>&1; then
        exit 1
    fi
    grep -Fx "$1" log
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
diff -r --exclude='*.meta' --exclude=Wire.cs "$output" "../../unity/com.sa.inbetween/Runtime/Portable"
cmp src/SA.Inbetween.Contract/Wire.cs "$output/Contract/Wire.cs"
