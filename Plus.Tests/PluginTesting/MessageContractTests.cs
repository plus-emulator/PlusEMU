using Plus.Plugin;
using Plus.Plugin.Contract;
using Xunit;

namespace Plus.Tests.PluginTesting.Contract;

public enum GiveResult
{
    Given,
    Self,
    NoneLeft,
}

public sealed record Gift(PlayerId From, DateTime At, string? Note);

[Message("starter.kudos_state")]
public sealed record KudosState(int Received, long Total, int? NextMilestone, bool Vip, double Ratio, IReadOnlyList<Gift> History, RoomId? Room)
{
    public static readonly KudosState Empty = new(0, 0, null, false, 0, [], null);
}

[Message("starter.give_kudos")]
public sealed record GiveKudosRequest(PlayerId To) : IRequest<GiveKudosAnswer>;

public sealed record GiveKudosAnswer(GiveResult Result, FurniId[] Furni, AvatarId Avatar);

[Message("starter.wave")]
public sealed record Wave(int Times = 1, string Text = "");

public sealed class KudosPanel : IMessageHandler<Wave>, IRequestHandler<GiveKudosRequest, GiveKudosAnswer>
{
    public ValueTask HandleAsync(Wave message, MessageContext context) => ValueTask.CompletedTask;

    public ValueTask<GiveKudosAnswer> HandleAsync(GiveKudosRequest request, MessageContext context) => throw new NotSupportedException();
}

[Message("starter.lists")]
public sealed record Lists(IReadOnlyList<int?> Maybe, int[]? Perhaps, List<string> Names, DateTimeOffset Seen);

[Message("other.state")]
public sealed record Foreign(int Value);

[Message("starter.odd")]
public sealed record Odd(Dictionary<string, int> Counts, float Speed);

[Message("starter.kudos_state")]
public sealed record SameName(int Value);

public sealed class MessageContractTests
{
    private const string Starter = """
        {
          "$comment": "Written by the build from the [Message] records. Do not edit.",
          "format": 1,
          "plugin": "starter",
          "messages": 3,
          "toClient": [
            {
              "name": "starter.kudos_state",
              "type": "KudosState"
            }
          ],
          "fromClient": [
            {
              "name": "starter.wave",
              "type": "Wave"
            }
          ],
          "requests": [
            {
              "name": "starter.give_kudos",
              "type": "GiveKudosRequest",
              "answer": "GiveKudosAnswer"
            }
          ],
          "types": {
            "Gift": {
              "kind": "record",
              "fields": [
                {
                  "name": "from",
                  "type": "PlayerId"
                },
                {
                  "name": "at",
                  "type": "DateTime"
                },
                {
                  "name": "note",
                  "type": "string?"
                }
              ]
            },
            "GiveKudosAnswer": {
              "kind": "record",
              "fields": [
                {
                  "name": "result",
                  "type": "GiveResult"
                },
                {
                  "name": "furni",
                  "type": "FurniId[]"
                },
                {
                  "name": "avatar",
                  "type": "AvatarId"
                }
              ]
            },
            "GiveKudosRequest": {
              "kind": "record",
              "fields": [
                {
                  "name": "to",
                  "type": "PlayerId"
                }
              ]
            },
            "GiveResult": {
              "kind": "enum",
              "members": [
                "Given",
                "Self",
                "NoneLeft"
              ]
            },
            "KudosState": {
              "kind": "record",
              "fields": [
                {
                  "name": "received",
                  "type": "int"
                },
                {
                  "name": "total",
                  "type": "long"
                },
                {
                  "name": "nextMilestone",
                  "type": "int?"
                },
                {
                  "name": "vip",
                  "type": "bool"
                },
                {
                  "name": "ratio",
                  "type": "double"
                },
                {
                  "name": "history",
                  "type": "Gift[]"
                },
                {
                  "name": "room",
                  "type": "RoomId?"
                }
              ]
            },
            "Wave": {
              "kind": "record",
              "fields": [
                {
                  "name": "times",
                  "type": "int",
                  "optional": true
                },
                {
                  "name": "text",
                  "type": "string",
                  "optional": true
                }
              ]
            }
          }
        }

        """;

    [Fact]
    public void TheContractListsEachMessageByDirectionWithItsTypes()
    {
        var json = MessageContract.Write([typeof(KudosPanel), typeof(KudosState), typeof(Wave), typeof(GiveKudosRequest), typeof(GiveKudosAnswer), typeof(Gift), typeof(GiveResult)], "starter", 3);

        Assert.Equal(Starter.ReplaceLineEndings("\n"), json);
    }

    [Fact]
    public void TheOrderOfTheTypesDoesNotChangeTheFile()
    {
        var forward = MessageContract.Write([typeof(KudosPanel), typeof(KudosState), typeof(Wave), typeof(GiveKudosRequest), typeof(GiveKudosAnswer)], "starter", 3);
        var backward = MessageContract.Write([typeof(GiveKudosAnswer), typeof(GiveKudosRequest), typeof(Wave), typeof(KudosState), typeof(KudosPanel)], "starter", 3);

        Assert.Equal(forward, backward);
    }

    [Fact]
    public void NullsAndListsCombine()
    {
        var json = MessageContract.Write([typeof(Lists)], "starter", 1)!;

        Assert.Contains("\"name\": \"maybe\",\n          \"type\": \"int?[]\"", json);
        Assert.Contains("\"name\": \"perhaps\",\n          \"type\": \"int[]?\"", json);
        Assert.Contains("\"name\": \"names\",\n          \"type\": \"string[]\"", json);
        Assert.Contains("\"name\": \"seen\",\n          \"type\": \"DateTime\"", json);
    }

    [Fact]
    public void APluginWithoutMessagesHasNoContract()
    {
        Assert.Null(MessageContract.Write([typeof(MessageContractTests)], "starter", 0));
        Assert.NotNull(MessageContract.Write([typeof(MessageContractTests)], "starter", 1));
    }

    [Fact]
    public void ANameOfAnotherPluginStopsTheBuild()
    {
        var error = Assert.Throws<MessageContractException>(() => MessageContract.Write([typeof(KudosState), typeof(Foreign)], "starter", 1));

        Assert.Equal(["Foreign has the message name 'other.state'. A message name of this plugin must start with 'starter.'."], error.Errors);
    }

    [Fact]
    public void ATypeThatAMessageCannotCarryIsNamedWithItsField()
    {
        var error = Assert.Throws<MessageContractException>(() => MessageContract.Write([typeof(Odd)], "starter", 1));

        Assert.Equal(2, error.Errors.Count);
        Assert.StartsWith("Odd.Counts has the type Dictionary<String, Int32>, which a message cannot carry. Use ", error.Errors[0]);
        Assert.StartsWith("Odd.Speed has the type Single, which a message cannot carry. Use ", error.Errors[1]);
        Assert.Contains("bool, int, long, double, string, DateTime", error.Errors[0]);
    }

    [Fact]
    public void TwoRecordsCannotShareAName()
    {
        var error = Assert.Throws<MessageContractException>(() => MessageContract.Write([typeof(KudosState), typeof(SameName)], "starter", 1));

        Assert.Contains("KudosState and SameName have the same message name 'starter.kudos_state'.", error.Errors);
    }
}

/// <summary>The build runs the messages tool. An error of the tool must be a build error line, so the build fails and names the file.</summary>
public sealed class MessageToolTests
{
    [Fact]
    public async Task ABrokenManifestIsABuildErrorOfTheManifest()
    {
        var folder = Directory.CreateTempSubdirectory("plus-messages-");

        try {
            var manifest = Path.Combine(folder.FullName, "plugin.json");
            await File.WriteAllTextAsync(manifest, "{ \"id\": ");

            var (exitCode, output) = await RunAsync(typeof(MessageToolTests).Assembly.Location, manifest, Path.Combine(folder.FullName, "messages.json"));

            Assert.Equal(1, exitCode);
            Assert.StartsWith($"{manifest} : error PLUS0100 : ", output);
        }
        finally {
            folder.Delete(true);
        }
    }

    [Fact]
    public async Task AMissingPluginIsABuildErrorOfThePlugin()
    {
        var folder = Directory.CreateTempSubdirectory("plus-messages-");

        try {
            var manifest = Path.Combine(folder.FullName, "plugin.json");
            var plugin = Path.Combine(folder.FullName, "missing.dll");
            await File.WriteAllTextAsync(manifest, "{ \"id\": \"starter\" }");

            var (exitCode, output) = await RunAsync(plugin, manifest, Path.Combine(folder.FullName, "messages.json"));

            Assert.Equal(1, exitCode);
            Assert.StartsWith($"{plugin} : error PLUS0100 : ", output);
        }
        finally {
            folder.Delete(true);
        }
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(params string[] arguments)
    {
        var start = new System.Diagnostics.ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host ? host : "dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add("exec");
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Plus.Plugin.Contract.dll"));

        foreach (var argument in arguments) {
            start.ArgumentList.Add(argument);
        }

        using var tool = System.Diagnostics.Process.Start(start)!;
        var output = tool.StandardOutput.ReadToEndAsync();
        var error = tool.StandardError.ReadToEndAsync();
        await tool.WaitForExitAsync();

        return (tool.ExitCode, await output + await error);
    }
}
