#!/usr/bin/env bash
# Packs the three packages of plugin authors into one folder: Plus.Plugin.Sdk,
# Plus.Plugin.Testing and Plus.Plugin.Templates. They are ready for NuGet.org.
# Usage: scripts/pack-plugin-packages.sh [folder]
set -euo pipefail
ROOT=$(cd "$(dirname "$0")/.." && pwd)
OUT=${1:-"$ROOT/artifacts/plugin-packages"}
mkdir -p "$OUT"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

dotnet pack "$ROOT/Plus.Plugin.Sdk" -c Release -o "$OUT" -v q
dotnet pack "$ROOT/Plus.Plugin.Testing" -c Release -o "$OUT" -v q
dotnet pack "$ROOT/templates/Plus.Plugin.Templates.csproj" -c Release -o "$OUT" -v q
ls "$OUT"/*.nupkg
