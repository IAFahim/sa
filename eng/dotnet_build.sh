#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
project="$1"
mkdir -p artifacts/tmp
export TMPDIR="$PWD/artifacts/tmp" NUGET_PACKAGES="$PWD/artifacts/nuget" DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1
dotnet build "$project" --configuration Release --disable-build-servers -m:1 -p:UseSharedCompilation=false "${@:2}"
