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

[Message("packaged.state")]
public sealed record PackagedState(int Count);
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

# The analyzers of the package reach the compiler of the plugin.
printf 'public static class Clock { public static System.DateTime Now => System.DateTime.UtcNow; }\n' > "$PLUGIN/Clock.cs"
DOTNET_CLI_HOME="$WORK/home" NUGET_PACKAGES="$WORK/packages" dotnet build "$PLUGIN" -c Release -v q --no-incremental > "$WORK/analyzer-build.log" 2>&1
rm "$PLUGIN/Clock.cs"
grep -q PLUS0006 "$WORK/analyzer-build.log" || { echo "FAIL: the analyzers of the package did not run"; cat "$WORK/analyzer-build.log"; exit 1; }

grep -q '"name": "packaged.state"' "$PLUGIN/messages.json" || { echo "FAIL: the build wrote no messages.json with the message record"; exit 1; }
echo '{}' > "$PLUGIN/messages.json"
if DOTNET_CLI_HOME="$WORK/home" NUGET_PACKAGES="$WORK/packages" dotnet build "$PLUGIN" -c Release -v q -p:ContinuousIntegrationBuild=true > "$WORK/ci-build.log" 2>&1; then
  echo "FAIL: a CI build passed with a stale messages.json"
  exit 1
fi
grep -q PLUS0101 "$WORK/ci-build.log" || { echo "FAIL: the CI build did not say that messages.json is stale"; cat "$WORK/ci-build.log"; exit 1; }
DOTNET_CLI_HOME="$WORK/home" NUGET_PACKAGES="$WORK/packages" dotnet build "$PLUGIN" -c Release -v q

# A message record may use a type of a referenced project. The messages tool must find its DLL.
LINKED="$WORK/linked"
rm -rf "$LINKED" "$WORK/shared" && mkdir -p "$LINKED" "$WORK/shared"
cp "$PLUGIN/nuget.config" "$LINKED/"
cat > "$WORK/shared/Shared.csproj" <<'EOF'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
  </PropertyGroup>
</Project>
EOF
printf 'namespace Shared;\n\npublic sealed record Prize(string Name, int Amount);\n' > "$WORK/shared/Prize.cs"
cat > "$LINKED/Linked.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <AssemblyName>linked</AssemblyName>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Plus.Plugin.Sdk" Version="$VERSION" />
    <ProjectReference Include="../shared/Shared.csproj" />
  </ItemGroup>
</Project>
EOF
printf '{\n  "id": "linked",\n  "name": "Linked",\n  "version": "1.0.0",\n  "sdk": "1.0"\n}\n' > "$LINKED/plugin.json"
cat > "$LINKED/LinkedPlugin.cs" <<'EOF'
using Plus.Plugin;

public sealed class LinkedPlugin : PluginBase;

[Message("linked.prize")]
public sealed record LinkedPrize(Shared.Prize Prize);
EOF
DOTNET_CLI_HOME="$WORK/home" NUGET_PACKAGES="$WORK/packages" dotnet build "$LINKED" -c Release -v q > "$WORK/linked-build.log" 2>&1 || { echo "FAIL: the plugin with a project reference did not build"; cat "$WORK/linked-build.log"; exit 1; }
grep -q '"name": "linked.prize"' "$LINKED/messages.json" 2>/dev/null || { echo "FAIL: messages.json misses a message record that uses a type of a referenced project"; cat "$WORK/linked-build.log"; exit 1; }

# An error of the messages tool fails the build.
printf '{ "id": "linked", "messages": [' > "$LINKED/plugin.json"
if DOTNET_CLI_HOME="$WORK/home" NUGET_PACKAGES="$WORK/packages" dotnet build "$LINKED" -c Release -v q > "$WORK/broken-build.log" 2>&1; then
  echo "FAIL: a build with a broken plugin.json passed"
  cat "$WORK/broken-build.log"
  exit 1
fi
grep -q PLUS0100 "$WORK/broken-build.log" || { echo "FAIL: the build did not show the error of the messages tool"; cat "$WORK/broken-build.log"; exit 1; }

PLUS_PACKAGED_PLUGIN="$OUT/packaged.dll" dotnet test "$ROOT/Plus.Tests" --filter "FullyQualifiedName~PluginPackageTests" -v q
echo "OK: a plugin built from the Plus.Plugin.Sdk $VERSION package runs its analyzers, writes messages.json, fails on a broken plugin.json, loads and answers its command."
