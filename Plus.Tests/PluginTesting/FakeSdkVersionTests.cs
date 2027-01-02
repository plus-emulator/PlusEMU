using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;

namespace Plus.Tests.PluginTesting;

public sealed class FakeSdkVersionTests
{
    [Fact]
    public async Task TheFakeHotelTakesAPluginBuiltForSdk1Point9()
    {
        await using var hotel = await StartBuiltFor("1.9");

        Assert.Equal("versioned", hotel.Plugin.Id);
    }

    [Fact]
    public async Task TheFakeHotelRefusesAPluginBuiltForSdk1Point10()
    {
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => StartBuiltFor("1.10"));

        Assert.Contains("'1.10'", refused.Message);
    }

    /// <summary>Builds a plugin with a plugin.json of its own, because the fake hotel reads the one inside the plugin's file.</summary>
    private static Task<FakeHotel> StartBuiltFor(string sdk)
    {
        var manifest = $$"""{ "id": "versioned", "name": "Versioned", "version": "1.0.0", "authors": [], "sdk": "{{sdk}}" }""";
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(PluginBase).Assembly.Location)
            .Distinct()
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create($"versioned{Guid.NewGuid():N}", [CSharpSyntaxTree.ParseText("public sealed class VersionedPlugin : Plus.Plugin.PluginBase;")], references,
            new(OutputKind.DynamicallyLinkedLibrary));
        using var file = new MemoryStream();
        var built = compilation.Emit(file, manifestResources: [new ResourceDescription("plugin.json", () => new MemoryStream(Encoding.UTF8.GetBytes(manifest)), isPublic: true)]);
        Assert.True(built.Success, string.Join("\n", built.Diagnostics));

        var plugin = Assembly.Load(file.ToArray()).GetType("VersionedPlugin")!;
        var start = typeof(FakeHotel).GetMethod(nameof(FakeHotel.StartAsync))!.MakeGenericMethod(plugin);

        return (Task<FakeHotel>)start.Invoke(null, [null])!;
    }
}
