using Plus.Plugin;

namespace Guide;

#region records
[Message("guide.state")]
public sealed record PointsState(PlayerId Player, long Points);

[Message("guide.claim")]
public sealed record Claim(string Reward);

[Message("guide.top")]
public sealed record TopRequest(int Count) : IRequest<TopAnswer>;

public sealed record TopAnswer(IReadOnlyList<long> Points);
#endregion

#region handlers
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
#endregion

#region infostand
/// <summary>The client part asks for the points of the player whose info stand is open.</summary>
[Message("guide.points_of")]
public sealed record PointsOfRequest(PlayerId Player) : IRequest<PointsOf>;

public sealed record PointsOf(long Points);

public sealed class InfoStandPoints(IStorage storage) : IRequestHandler<PointsOfRequest, PointsOf>
{
    public async ValueTask<PointsOf> HandleAsync(PointsOfRequest request, MessageContext context) =>
        new((await storage.Table<PointsRow>().GetAsync(request.Player))?.Points ?? 0);
}
#endregion
