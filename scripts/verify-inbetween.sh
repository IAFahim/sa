#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../inbetween"

dotnet restore SA.Inbetween.sln
dotnet build SA.Inbetween.sln --no-restore -c Release -warnaserror
dotnet build tools/SA.Inbetween.Benchmarks -c Release -warnaserror
dotnet build tools/SA.Inbetween.CodecBenchmarks -c Release -warnaserror
dotnet format SA.Inbetween.sln --no-restore --verify-no-changes
for project in tests/*.Tests; do
  dotnet test --no-build -c Release --project "$project"
done
