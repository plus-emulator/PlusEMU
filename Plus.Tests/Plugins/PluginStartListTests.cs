using System.Text;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests.Plugins;

public sealed class PluginStartListTests : IDisposable
{
    private const string Files = "sha256:9c9b484849d4ce14d83244b3ae0740dfb5b4fba0574eb261229b80ea2dce282b";

    private readonly string _root = Directory.CreateTempSubdirectory("plus-start-list-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Put(string path, string content) => Put(path, Encoding.UTF8.GetBytes(content));

    private void Put(string path, byte[] content)
    {
        var file = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, content);
    }

    private static PluginStartList Parse(string json) => PluginStartList.Parse(Encoding.UTF8.GetBytes(json));

    private static string Entry(string fields) => $$"""{ "format": 1, "plugins": { "fishing": { {{fields}} } } }""";

    [Fact]
    public void AnEmptyFolderHasTheHashOfNoLines() =>
        Assert.Equal("sha256:e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", PluginFilesHash.Of(_root));

    [Fact]
    public void AFolderWithOneFileHasAFixedHash()
    {
        Put("fishing.dll", "abc");

        Assert.Equal(Files, PluginFilesHash.Of(_root));
    }

    [Fact]
    public void TheLinesOfTheHashAreSortedByTheBytesOfThePath()
    {
        Put("fishing.dll", "abc");
        Put("Zebra.txt", "");
        Put("data/table.txt", "hello\n");
        Put("data-x.txt", "1");
        Put("data.txt", "22");
        Put("data/deep/a.bin", [0, 255, 13, 10]);
        Put("data/.managed", "{}");
        Put("\uFF5E.txt", "wide");
        Put("\U00020000.txt", "rare");

        Assert.Equal("sha256:8ec188462241bea8b89c08400848fbf05619d535993e750a101524faf5723d1a", PluginFilesHash.Of(_root));
    }

    [Fact]
    public void TheMarkerAndTheFileOfTheStagedCopyAreNotInTheHash()
    {
        Put("fishing.dll", "abc");
        Put(".managed", """{ "id": "fishing", "install": 3 }""");
        Put(".complete", "");

        Assert.Equal(Files, PluginFilesHash.Of(_root));
    }

    [Fact]
    public void AFileNameThatCouldFakeALineHasNoHash()
    {
        if (OperatingSystem.IsWindows()) {
            return;
        }

        Put("a\tb", "abc");
        Assert.Null(PluginFilesHash.Of(_root));
        File.Delete(Path.Combine(_root, "a\tb"));
        Put("a\nb", "abc");

        Assert.Null(PluginFilesHash.Of(_root));
    }

    [Fact]
    public void AStartListGivesItsEntries()
    {
        var list = Parse($$"""
            {
              "format": 1,
              "plugins": {
                "fishing": { "install": 3, "files": "{{Files}}", "state": "on", "before": { "files": "{{Files}}", "afterRun": true } },
                "weather": { "install": 1, "files": "{{Files}}", "state": "blocked", "later": 5 },
                "levels": { "install": 2, "files": "{{Files}}", "state": "off", "before": null }
              }
            }
            """);

        Assert.Null(list.Problem);
        Assert.Equal(new StartListEntry(3, Files, StartListState.On, new(Files, true)), list.Plugins["fishing"]);
        Assert.Equal(new StartListEntry(1, Files, StartListState.Blocked, null), list.Plugins["weather"]);
        Assert.Equal(new StartListEntry(2, Files, StartListState.Off, null), list.Plugins["levels"]);
        Assert.Equal(["fishing", "levels", "weather"], list.Ids.Order());
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ broken")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{ "format": 1 }""")]
    [InlineData("""{ "format": 1, "plugins": [] }""")]
    [InlineData("""{ "format": 2, "plugins": {} }""")]
    [InlineData("""{ "format": "1", "plugins": {} }""")]
    [InlineData("""{ "format": 1, "plugins": {}, "plugins": {} }""")]
    public void AStartListInAnotherFormIsBroken(string json) => Assert.Equal(PluginStartList.Broken, Parse(json).Problem);

    [Theory]
    [InlineData($$""" "files": "{{Files}}", "state": "on" """)]
    [InlineData($$""" "install": 0, "files": "{{Files}}", "state": "on" """)]
    [InlineData($$""" "install": 1.5, "files": "{{Files}}", "state": "on" """)]
    [InlineData($$""" "install": "1", "files": "{{Files}}", "state": "on" """)]
    [InlineData(""" "install": 1, "state": "on" """)]
    [InlineData(""" "install": 1, "files": "sha256:9c9b", "state": "on" """)]
    [InlineData(""" "install": 1, "files": "sha256:9C9B484849D4CE14D83244B3AE0740DFB5B4FBA0574EB261229B80EA2DCE282B", "state": "on" """)]
    [InlineData($$""" "install": 1, "files": "{{Files}}" """)]
    [InlineData($$""" "install": 1, "files": "{{Files}}", "state": "ON" """)]
    [InlineData($$""" "install": 1, "files": "{{Files}}", "state": "on", "before": 5 """)]
    [InlineData($$""" "install": 1, "files": "{{Files}}", "state": "on", "before": { "files": "{{Files}}" } """)]
    public void ABrokenEntryBreaksTheListAndItsIdIsStillKnown(string fields)
    {
        var list = Parse(Entry(fields));

        Assert.Equal(PluginStartList.Broken, list.Problem);
        Assert.Contains("fishing", list.Ids);
    }

    [Fact]
    public void AStartListThatIsNotThereIsMissing()
    {
        var list = PluginStartList.Read(Path.Combine(_root, "marketplace", "managed.json"));

        Assert.Equal(PluginStartList.Missing, list.Problem);
        Assert.Empty(list.Ids);
    }

    [Fact]
    public void AStartListIsReadFromItsFile()
    {
        Put("managed.json", Entry($$""" "install": 3, "files": "{{Files}}", "state": "on" """));

        Assert.Equal(3, PluginStartList.Read(Path.Combine(_root, "managed.json")).Plugins["fishing"].Install);
    }
}
