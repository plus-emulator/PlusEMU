# Messages to the client part

A plugin can have a client part: code that runs in Volt, the web client, and shows a window or a panel. The plugin and its client part talk with named messages. This page covers the plugin side. The [Volt plan](../volt-plugins-and-themes-plan.md) covers the client part, and the [message contract](../client-messages.md) has every detail of the packets.

## Message records

A message is a record with `[Message]`. Its name starts with the plugin id and a dot:

<!-- sample: docs/plugins/authors/samples/Guide/Messages.cs#records -->
```csharp
[Message("guide.state")]
public sealed record PointsState(PlayerId Player, long Points);

[Message("guide.claim")]
public sealed record Claim(string Reward);

[Message("guide.top")]
public sealed record TopRequest(int Count);

[Message("guide.top_answer")]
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
- `IRequestHandler<TRequest, TAnswer>` answers a request. The client part gets the answer.
- All of them run on the plugin's queue.

## The messages number

Set `messages` in `plugin.json` when the plugin has a client part, for example `"messages": 1`. The client part states the same number. Volt starts the client part only when the two numbers are equal. Raise the number when you change a message so that an older client part cannot read it.

## Rules

- A message from a client part has at most 8 KB of JSON, a message to it at most 64 KB.
- A player sends at most 10 messages per second to plugins.
- A message from a client part whose JSON does not fit the record is dropped. It comes from a player, so it is not an error of the plugin.
- Sending a record without a name of the plugin throws `InvalidOperationException`.

## Test messages

The fake hotel sends every message through JSON, as the emulator does. `ClientReadyAsync` makes the client part ready. `SendFromClientAsync` and `RequestFromClientAsync` play the client part. `player.Messages` has what reached the client part:

<!-- sample: docs/plugins/authors/samples/Guide.Tests/GuideTests.cs#messages -->
```csharp
[Fact]
public async Task TheClientPartGetsThePoints()
{
    await using var hotel = await FakeHotel.StartAsync<GuidePlugin>();
    var frank = await hotel.LoginAsync("Frank");

    await hotel.ClientReadyAsync(frank);
    var top = await hotel.RequestFromClientAsync<TopAnswer>(frank, new TopRequest(3));

    Assert.Equal(new PointsState(frank.Id, 10), frank.Messages[^1]);
    Assert.Equal([10L], top!.Points);
}
```
