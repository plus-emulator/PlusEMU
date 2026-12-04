using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Plus.Plugin;
using Plus.Plugin.Analyzers;
using Xunit;

namespace Plus.Tests.PluginTesting;

/// <summary>The analyzers of the SDK on small plugins. Each result is the rule id and the line.</summary>
public sealed class PluginAnalyzerTests
{
    private const string Usings = "using Plus.Plugin;\nusing System;\nusing System.Threading.Tasks;\n";

    [Fact]
    public async Task ACallInAHookIsFlaggedButNotOneHandedToTheQueue()
    {
        var found = await Diagnose("""
            public sealed class Talks(IPluginQueue queue) : IHook<PlayerChatting>
            {
                public void Handle(PlayerChatting e)
                {
                    _ = e.Player.WhisperAsync("now");
                    queue.Post(async _ => await e.Player.WhisperAsync("later"));
                    var vip = e.Player.Has(Keys.Vip);
                }
            }

            public static class Keys
            {
                [PermissionKey]
                public const string Vip = "demo.vip";
            }

            public sealed class Handler : IEventHandler<PlayerLoggedIn>
            {
                public async ValueTask HandleAsync(PlayerLoggedIn e, EventContext context) => await e.Player.WhisperAsync("hi");
            }
            """);

        Assert.Equal(["PLUS0001 8"], found);
    }

    [Fact]
    public async Task AMessageNameOfAnotherPluginIsFlagged()
    {
        var code = """
            [Message("other.state")]
            public sealed record Foreign(int Value);

            [Message("demo.state")]
            public sealed record Own(int Value);
            """;

        Assert.Equal(["PLUS0002 4"], await Diagnose(code));
        Assert.Empty(await Diagnose(code, pluginJson: null));
    }

    [Fact]
    public async Task APermissionKeyTextInACallIsFlagged()
    {
        var found = await Diagnose("""
            public sealed class Reads : IEventHandler<PlayerLoggedIn>
            {
                public ValueTask HandleAsync(PlayerLoggedIn e, EventContext context)
                {
                    var vip = e.Player.Has("demo.vip");
                    var max = e.Player.Number("demo.max", 3);

                    return ValueTask.CompletedTask;
                }
            }
            """);

        Assert.Equal(["PLUS0003 8", "PLUS0003 9"], found);
    }

    [Fact]
    public async Task AFieldThatChangesInAHookClassIsFlagged()
    {
        var found = await Diagnose("""
            public sealed class Counts : IHook<PlayerChatting>
            {
                private int _lines;
                private readonly object _lock = new();
                private static int _all;

                public void Handle(PlayerChatting e) { }
            }

            public sealed class NoHook
            {
                private int _free;
            }
            """);

        Assert.Equal(["PLUS0004 6", "PLUS0004 8"], found);
    }

    [Fact]
    public async Task AnAutoPropertyThatChangesInAHookClassIsFlagged()
    {
        var found = await Diagnose("""
            public sealed class Counts : IHook<PlayerChatting>
            {
                public int Lines { get; set; }
                public int Start { get; init; }
                public int Fixed { get; }
                public int Computed => Lines + 1;
                public static int All { get; private set; }

                public void Handle(PlayerChatting e) { }
            }

            public sealed class NoHook
            {
                public int Free { get; set; }
            }
            """);

        Assert.Equal(["PLUS0004 6", "PLUS0004 10"], found);
    }

    [Fact]
    public async Task WiredBoxesAndFurniInteractionsFollowTheHookRules()
    {
        var found = await Diagnose("""
            public sealed class Effect(IPlayers players) : IWiredEffect
            {
                private int _runs;

                public void Run(WiredHook hook, RoomActions actions) => _ = players.ProfileAsync(new PlayerId(1));
            }

            public sealed class Condition(IPlayers players) : IWiredCondition
            {
                public bool Check(WiredHook hook) => players.ProfileAsync(new PlayerId(1)).IsCompleted;
            }

            public sealed class Lamp(IPlayers players) : IFurniInteraction
            {
                public void OnUse(FurniUse use, RoomActions actions) => _ = players.ProfileAsync(new PlayerId(1));

                public void Later() => _ = players.ProfileAsync(new PlayerId(1));
            }
            """);

        Assert.Equal(["PLUS0004 6", "PLUS0001 8", "PLUS0001 13", "PLUS0001 18"], found);
    }

    [Fact]
    public async Task TheClockOfDateTimeIsFlagged()
    {
        var found = await Diagnose("""
            public sealed class Times(TimeProvider clock)
            {
                public DateTime A => DateTime.UtcNow;
                public DateTime B => DateTime.Now;
                public DateTimeOffset C => clock.GetUtcNow();
                public DateTime D => DateTime.MinValue;
            }
            """);

        Assert.Equal(["PLUS0006 6", "PLUS0006 7"], found);
    }

    private static async Task<string[]> Diagnose(string code, string? pluginJson = """{ "id": "demo" }""")
    {
        var tree = CSharpSyntaxTree.ParseText(Usings + code, new CSharpParseOptions(LanguageVersion.Preview), path: "Plugin.cs");
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(PluginBase).Assembly.Location)
            .Distinct()
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("demo", [tree], references, new(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var errors = compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors));

        ImmutableArray<AdditionalText> files = pluginJson == null ? [] : [new Text("plugin.json", pluginJson)];
        var found = await compilation.WithAnalyzers([new PluginAnalyzer()], new AnalyzerOptions(files)).GetAnalyzerDiagnosticsAsync();

        return found.OrderBy(diagnostic => diagnostic.Location.SourceSpan.Start)
            .Select(diagnostic => $"{diagnostic.Id} {diagnostic.Location.GetLineSpan().StartLinePosition.Line + 1}")
            .ToArray();
    }

    private sealed class Text(string path, string text) : AdditionalText
    {
        public override string Path => path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }
}
