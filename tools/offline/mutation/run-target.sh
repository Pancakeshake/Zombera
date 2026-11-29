#!/usr/bin/env bash
# S6: run Stryker on one target folder (tools/offline/mutation/<target>) with the run folder as cwd.
# usage: run-target.sh <target> <runDir>
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd -W)"
target="$1"; out="$2/$1"
mkdir -p "$out" && cd "$out"
tests=$(ls "$here/$target"/tests/*.csproj)
/a/Temp/dotnet-tools/stryker/dotnet-stryker.exe \
  --config-file "$here/$target/stryker-config.json" \
  --test-project "$tests" --output "$(pwd -W)" --log-to-file > stryker.out 2>&1
