#!/usr/bin/env bash
# Packs Plus.Plugin.Sdk and Plus.Plugin.Testing into a local folder, installs the
# plus-plugin template from templates/plus-plugin, makes a new plugin with it,
# builds the plugin and runs its tests.
# The package cache, the .NET home and the template install of the check stay in
# the work folder, so the check changes nothing for other users of the machine.
# The tests of the new plugin need xunit from nuget.org.
# Usage: scripts/check-plugin-template.sh [work folder]
set -euo pipefail
ROOT=$(cd "$(dirname "$0")/.." && pwd)
WORK=${1:-$(mktemp -d)}
mkdir -p "$WORK" && WORK=$(cd "$WORK" && pwd)
FEED="$WORK/feed"
PLUGIN="$WORK/Greeter"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_CLI_HOME="$WORK/home"

dotnet pack "$ROOT/Plus.Plugin.Sdk" -c Release -o "$FEED" -v q
dotnet pack "$ROOT/Plus.Plugin.Testing" -c Release -o "$FEED" -v q

dotnet new install "$ROOT/templates/plus-plugin" --force
rm -rf "$PLUGIN"
dotnet new plus-plugin -n Greeter -o "$PLUGIN"

cat > "$PLUGIN/nuget.config" <<EOF
<configuration>
  <packageSources>
    <clear />
    <add key="plus-local" value="$FEED" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
EOF

export NUGET_PACKAGES="$WORK/packages"
# Packages of the same version from an earlier run must not be used again.
rm -rf "$NUGET_PACKAGES/plus.plugin.sdk" "$NUGET_PACKAGES/plus.plugin.testing"

dotnet build "$PLUGIN" -v q
OUT="$PLUGIN/Greeter/bin/Debug/net11.0"
test -f "$OUT/greeter.dll" || { echo "FAIL: the build gave no greeter.dll"; exit 1; }
if [ -e "$OUT/Plus.Plugin.Sdk.dll" ]; then
  echo "FAIL: the SDK DLL was copied next to the plugin DLL"
  exit 1
fi

dotnet test "$PLUGIN" --no-build
echo "OK: dotnet new plus-plugin made a plugin that builds and passes its tests."
