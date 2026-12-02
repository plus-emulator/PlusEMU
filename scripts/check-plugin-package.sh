#!/usr/bin/env bash
# Packs the plugin SDK into a local folder, builds a plugin that uses only the
# package, and loads that plugin in a real plugin process with the plugin tests.
# The package cache and the .NET home of the check stay in the work folder, so
# the check changes nothing for other users of the machine.
# Usage: scripts/check-plugin-package.sh [work folder]
set -euo pipefail
ROOT=$(cd "$(dirname "$0")/.." && pwd)
WORK=${1:-$(mktemp -d)}
mkdir -p "$WORK" && WORK=$(cd "$WORK" && pwd)
FEED="$WORK/feed"
PLUGIN="$WORK/packaged"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

dotnet pack "$ROOT/Plus.Plugin.Sdk" -c Release -o "$FEED" -v q
VERSION=$(sed -n 's|.*<Version>\(.*\)</Version>.*|\1|p' "$ROOT/Plus.Plugin.Sdk/Plus.Plugin.Sdk.csproj")

rm -rf "$PLUGIN" && mkdir -p "$PLUGIN"
cat > "$PLUGIN/nuget.config" <<EOF
<configuration>
  <packageSources>
    <clear />
    <add key="plus-local" value="$FEED" />
  </packageSources>
</configuration>
EOF
cat > "$PLUGIN/Packaged.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <AssemblyName>packaged</AssemblyName>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Plus.Plugin.Sdk" Version="$VERSION" />
  </ItemGroup>
</Project>
EOF
cat > "$PLUGIN/plugin.json" <<'EOF'
{
  "id": "packaged",
  "name": "Packaged",
  "version": "1.0.0",
  "sdk": "1.0"
}
EOF
cat > "$PLUGIN/PackagedPlugin.cs" <<'EOF'
using Plus.Plugin;

public sealed class PackagedPlugin : PluginBase;

[Command("packaged")]
public sealed class PackagedCommand : ICommand
{
    public ValueTask ExecuteAsync(CommandContext context)
    {
        context.Reply("Built from the package.");

        return ValueTask.CompletedTask;
    }
}
EOF

# A package of the same version from an earlier run must not be used again.
rm -rf "$WORK/packages/plus.plugin.sdk"
DOTNET_CLI_HOME="$WORK/home" NUGET_PACKAGES="$WORK/packages" dotnet build "$PLUGIN" -c Release -v q
OUT="$PLUGIN/bin/Release/net11.0"

test -f "$OUT/packaged.dll" || { echo "FAIL: the build gave no packaged.dll"; exit 1; }
test -f "$OUT/packaged.runtimeconfig.json" || { echo "FAIL: the package did not switch on EnableDynamicLoading"; exit 1; }
if [ -e "$OUT/Plus.Plugin.Sdk.dll" ]; then
  echo "FAIL: the SDK DLL was copied next to the plugin DLL"
  exit 1
fi

PLUS_PACKAGED_PLUGIN="$OUT/packaged.dll" dotnet test "$ROOT/Plus.Tests" --filter "FullyQualifiedName~PluginPackageTests" -v q
echo "OK: a plugin built from the Plus.Plugin.Sdk $VERSION package loads and answers its command."
