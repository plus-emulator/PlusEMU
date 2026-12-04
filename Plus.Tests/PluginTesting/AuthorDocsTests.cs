using System.Text.RegularExpressions;
using Xunit;

namespace Plus.Tests.PluginTesting;

/// <summary>
/// The code in the pages for plugin authors comes from files that the build compiles. A block after
/// <c>&lt;!-- sample: path#region --&gt;</c> must equal that region of the file, so a sample cannot go stale.
/// Set PLUS_FIX_DOC_SAMPLES=1 to write the current code into the pages.
/// </summary>
public sealed partial class AuthorDocsTests
{
    [Fact]
    public void EveryCodeSampleMatchesTheFileItComesFrom()
    {
        var root = RepositoryRoot();
        var stale = new List<string>();

        foreach (var page in Directory.GetFiles(Path.Combine(root, "docs", "plugins", "authors"), "*.md").Order(StringComparer.Ordinal)) {
            var text = File.ReadAllText(page);
            var current = Sample().Replace(text, match => match.Groups["head"].Value + Code(root, match.Groups["path"].Value, match.Groups["region"].Value) + "```\n");

            if (current != text) {
                stale.Add(Path.GetFileName(page));

                if (Environment.GetEnvironmentVariable("PLUS_FIX_DOC_SAMPLES") == "1") {
                    File.WriteAllText(page, current);
                }
            }
        }

        Assert.Empty(stale);
    }

    [Fact]
    public void EveryCSharpBlockHasASource()
    {
        foreach (var page in Directory.GetFiles(Path.Combine(RepositoryRoot(), "docs", "plugins", "authors"), "*.md")) {
            var text = File.ReadAllText(page);

            Assert.True(CSharpBlock().Matches(text).Count == Sample().Matches(text).Count(match => match.Groups["head"].Value.Contains("```csharp", StringComparison.Ordinal)),
                $"{Path.GetFileName(page)} has a C# block without a sample line in front of it.");
        }
    }

    /// <summary>The lines of a region, or of the whole file without region lines, with the common indent taken away.</summary>
    private static string Code(string root, string path, string region)
    {
        var file = Path.Combine(root, path);
        Assert.True(File.Exists(file), $"The sample file {path} does not exist.");
        var lines = File.ReadAllLines(file).AsEnumerable();

        if (region.Length > 0) {
            lines = lines.SkipWhile(line => line.Trim() != $"#region {region}").Skip(1).TakeWhile(line => line.Trim() != "#endregion").ToList();
            Assert.True(lines.Any(), $"The region {region} in {path} is missing or empty.");
        }

        var kept = lines.Where(line => !line.TrimStart().StartsWith("#region", StringComparison.Ordinal) && !line.TrimStart().StartsWith("#endregion", StringComparison.Ordinal)).ToList();
        var indent = kept.Where(line => line.Trim().Length > 0).Select(line => line.Length - line.TrimStart().Length).DefaultIfEmpty(0).Min();

        return string.Concat(kept.Select(line => (line.Length >= indent ? line[indent..] : line.TrimStart()) + "\n"));
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "Plus Emulator.sln"))) {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }

    [GeneratedRegex(@"(?<head><!-- sample: (?<path>[^#\s]+)(?:#(?<region>[\w-]+))? -->\n```\w+\n)(?<code>.*?)```\n", RegexOptions.Singleline)]
    private static partial Regex Sample();

    [GeneratedRegex(@"^```csharp$", RegexOptions.Multiline)]
    private static partial Regex CSharpBlock();
}
