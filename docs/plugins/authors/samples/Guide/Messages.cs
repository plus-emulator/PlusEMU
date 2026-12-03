using Plus.Plugin;

namespace Guide;

#region records
[Message("guide.state")]
public sealed record PointsState(PlayerId Player, long Points);

[Message("guide.claim")]
public sealed record Claim(string Reward);

[Message("guide.top")]
public sealed record TopRequest(int Count) : IRequest<TopAnswer>;

[Message("guide.top_answer")]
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
