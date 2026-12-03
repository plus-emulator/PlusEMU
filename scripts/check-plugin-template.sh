#!/usr/bin/env bash
# Packs Plus.Plugin.Sdk, Plus.Plugin.Testing and Plus.Plugin.Templates into a local
# folder, installs the template from its package, makes a new plugin with it,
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

"$ROOT/scripts/pack-plugin-packages.sh" "$FEED"

dotnet new uninstall Plus.Plugin.Templates > /dev/null 2>&1 || true
dotnet new install "$FEED"/Plus.Plugin.Templates.*.nupkg --force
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

dotnet build "$PLUGIN" -v q -warnaserror
OUT="$PLUGIN/Greeter/bin/Debug/net11.0"
test -f "$OUT/greeter.dll" || { echo "FAIL: the build gave no greeter.dll"; exit 1; }
if [ -e "$OUT/Plus.Plugin.Sdk.dll" ]; then
  echo "FAIL: the SDK DLL was copied next to the plugin DLL"
  exit 1
fi

dotnet test "$PLUGIN" --no-build
echo "OK: dotnet new plus-plugin made a plugin that builds and passes its tests."
