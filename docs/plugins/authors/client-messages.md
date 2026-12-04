# Messages to the client part

A plugin can have a client part: code that runs in Volt, the web client, and shows a window or a panel. The plugin and its client part talk with named messages. This page covers the plugin side. [Messages in Volt](https://github.com/plus-emulator/Volt/blob/main/docs/plugins/messages.md) covers the client part, and the [message contract](../client-messages.md) has every detail of the packets.

## Message records

A message is a record with `[Message]`. Its name starts with the plugin id and a dot. A request also implements `IRequest<TAnswer>`, which names the type of its answer. The answer record needs no `[Message]`: it goes back with its request.

<!-- sample: docs/plugins/authors/samples/Guide/Messages.cs#records -->
```csharp
[Message("guide.state")]
public sealed record PointsState(PlayerId Player, long Points);

[Message("guide.claim")]
public sealed record Claim(string Reward);

[Message("guide.top")]
public sealed record TopRequest(int Count) : IRequest<TopAnswer>;

public sealed record TopAnswer(IReadOnlyList<long> Points);
```

A property can be a `bool`, `int`, `long`, `double`, `string`, `DateTime` (in UTC), an enum, a typed id such as `PlayerId`, a list of these, or another record of these. In JSON the property names are in camel case, an enum is its name, and a typed id is a number.

## Send and receive

<!-- sample: docs/plugins/authors/samples/Guide/Messages.cs#handlers -->
```csharp
public sealed class PointsPanel(IClientMessages client, IStorage storage) : IEventHandler<ClientPartReady>, IMessageHandler<Claim>, IRequestHandler<TopRequest, TopAnswer>
{
    public async ValueTask HandleAsync(ClientPartReady e, EventContext context) => await SendStateAsync(e.Player);

    public async ValueTask HandleAsync(Claim message, MessageContext context)
    {
        await context.Player.WhisperAsync($"You asked for {message.Reward}.");
        await SendStateAsync(context.Player);
    }

    public async ValueTask<TopAnswer> HandleAsync(TopRequest request, MessageContext context)
    {
        var rows = await storage.Table<PointsRow>().TopAsync(row => row.Points, Math.Clamp(request.Count, 1, 10));

        return new(rows.Select(row => row.Points).ToList());
    }

    private async ValueTask SendStateAsync(IPlayer player)
    {
        var row = await storage.Table<PointsRow>().GetAsync(player.Id);
        await client.SendAsync(player, new PointsState(player.Id, row?.Points ?? 0));
    }
}
```

- `ClientPartReady` comes when the client part of a player has started. Send the first data then.
- `IClientMessages.SendAsync` sends a record to one player. It is dropped while the client part of that player is not ready. `IsReady` tells you if it is.
- `IMessageHandler<T>` gets a message from the client part.
- `IRequestHandler<TRequest, TAnswer>` answers a request. The client part gets the answer. `TRequest` must implement `IRequest<TAnswer>` with the same answer type, or the plugin does not build.
- All of them run on the plugin's queue.

## Data for an info stand or a menu

The client part can add a line to the info stand of a player, or an entry to the menu of an avatar (see [the extension points of Volt](https://github.com/plus-emulator/Volt/blob/main/docs/plugins/extension-points.md)). The data for it often lives on the server, for example the level or the clan of the player that the info stand shows. The client part asks for it with a request that names the player:

<!-- sample: docs/plugins/authors/samples/Guide/Messages.cs#infostand -->
```csharp
/// <summary>The client part asks for the points of the player whose info stand is open.</summary>
[Message("guide.points_of")]
public sealed record PointsOfRequest(PlayerId Player) : IRequest<PointsOf>;

public sealed record PointsOf(long Points);

public sealed class InfoStandPoints(IStorage storage) : IRequestHandler<PointsOfRequest, PointsOf>
{
    public async ValueTask<PointsOf> HandleAsync(PointsOfRequest request, MessageContext context) =>
        new((await storage.Table<PointsRow>().GetAsync(request.Player))?.Points ?? 0);
}
```

A test plays the client part of one player who looks at another:

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#infostand -->
```csharp
[Fact]
public async Task TheInfoStandShowsThePointsOfAnotherPlayer()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
    var frank = await hotel.LoginAsync("Frank");
    var ann = await hotel.LoginAsync("Ann");

    var points = await hotel.RequestFromClientAsync(ann, new PointsOfRequest(frank.Id));

    Assert.Equal(new PointsOf(10), points);
}
```

The handler reads storage, so it also works for a player who is offline. Keep the answer small: the client part may ask each time the info stand opens.

## The messages number

Set `messages` in `plugin.json` when the plugin has a client part, for example `"messages": 1`. Volt starts the client part only when its number is the same. Raise the number when you change a message so that an older client part cannot read it.

## `messages.json`

Each build writes `messages.json` next to `plugin.json`. It lists every message record, its direction, its fields and the `messages` number. The build of the client part reads it and makes the TypeScript types, so you write each record once, in C#. Commit the file.

- A message name that does not start with the plugin id and a dot stops the build.
- A field type that a message cannot carry stops the build. The error names the record and the field.
- With `ContinuousIntegrationBuild=true`, as in a CI build, the build does not write the file. It stops when the file in the folder is not current.
- A plugin without messages and without a `messages` number gets no file.
- Set `<PlusPluginMessages>false</PlusPluginMessages>` in the project file to skip the file.

The format is in [the message contract](../client-messages.md#messagesjson).

## Rules

- A message from a client part has at most 8 KB of JSON, a message to it at most 64 KB.
- A player sends at most 10 messages per second to plugins.
- A message from a client part whose JSON does not fit the record is dropped. It comes from a player, so it is not an error of the plugin.
- Sending a record without a name of the plugin throws `InvalidOperationException`.
- A handler for a record without a name of the plugin is not used, and the plugin log says why. The fake hotel stops the start instead, so your test shows the mistake.

## Test messages

The fake hotel sends every message through JSON, as the emulator does. `ClientReadyAsync` makes the client part ready. `SendFromClientAsync` and `RequestFromClientAsync` play the client part. `RequestFromClientAsync` returns the answer with its type from `IRequest<TAnswer>`. It throws when the plugin has no handler for the request, or when the handler failed. `player.Messages` has what reached the client part:

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#messages -->
```csharp
[Fact]
public async Task TheClientPartGetsThePoints()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
    var frank = await hotel.LoginAsync("Frank");

    await hotel.ClientReadyAsync(frank);
    var top = await hotel.RequestFromClientAsync(frank, new TopRequest(3));

    Assert.Equal(new PointsState(frank.Id, 10), frank.Messages[^1]);
    Assert.Equal([10L], top.Points);
}
```
