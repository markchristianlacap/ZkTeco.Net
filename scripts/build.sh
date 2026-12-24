#!/usr/bin/env bash
set -euo pipefail

root_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
configuration="${CONFIGURATION:-Release}"

cd "$root_dir"

dotnet restore ZkTeco.Net.sln
dotnet build ZkTeco.Net.sln --configuration "$configuration" --no-restore
dotnet test ZkTeco.Net.sln --configuration "$configuration" --no-build --no-restore \
  --logger "trx;LogFileName=results.trx" \
  --results-directory "$root_dir/TestResults"
dotnet pack ZkTeco.Net/ZkTeco.Net.csproj --configuration "$configuration" \
  --no-build --no-restore --output "$root_dir/artifacts"

printf 'Build complete. NuGet package(s) are in %s/artifacts/.\n' "$root_dir"
