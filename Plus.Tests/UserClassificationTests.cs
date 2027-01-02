using Plus.Communication.Packets.Incoming.Moderation;
using Plus.Communication.Packets.Outgoing.Moderation;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Moderation;
using Plus.HabboHotel.Moderation.Sanctions;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Users;
using Xunit;

namespace Plus.Tests;

public sealed class UserClassificationTests
{
    private static readonly DateTimeOffset Now = new(2042, 2, 3, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task StaffSeeTheClassesOfThePlayersInTheirRoom()
    {
        var room = TestRoomWithFurni.Create(42);
        var (staff, sent) = Player(1, "Staff", EditorTestSupport.Access([PermissionKeys.ModerationTool]));
        var (regular, regularSent) = Player(2, "Anna");
        var (troubled, _) = Player(3, "Bert");
        troubled.GetHabbo().TimeMuted = 60;
        troubled.GetHabbo().TradingLockExpiresAt = Now.AddDays(1);
        troubled.GetHabbo().AccountCreatedAt = Now.AddDays(-1);

        foreach (var client in new[] { staff, regular, troubled }) {
            TestRoomWithFurni.Enter(room, client);
        }

        var (elsewhere, _) = Player(4, "Cora");
        var service = Service(staff, regular, troubled, elsewhere);
        await new ClassifyRoomUsersEvent(service).Parse(staff, HabbiconTestSupport.Incoming(""));
        Assert.Equal(Payload([new(2, "Anna", "regular"), new(3, "Bert", "new, muted, trade_locked, sanctioned"), new(1, "Staff", "staff")]), Assert.Single(sent).Payload);

        sent.Clear();
        service.ShowRoom(staff, "Muted");
        Assert.Equal(Payload([new(3, "Bert", "new, muted, trade_locked, sanctioned")]), Assert.Single(sent).Payload);

        sent.Clear();
        await new ClassifyPeerUsersEvent(service).Parse(staff, HabbiconTestSupport.Incoming("regular"));
        Assert.Equal(Payload([new(2, "Anna", "regular"), new(4, "Cora", "regular")]), Assert.Single(sent).Payload);

        service.ShowRoom(regular, "");
        await new ClassifyPeerUsersEvent(service).Parse(regular, HabbiconTestSupport.Incoming(""));
        Assert.Empty(regularSent);
    }

    private static UserClassificationService Service(params GameClient[] online) => new(
        CatalogSnapshotTestSupport.Proxy<IPlayerSanctionStore>((_, _) => new HashSet<int> { 3 }),
        CatalogSnapshotTestSupport.Proxy<IGameClientManager>((_, _) => online), new Microsoft.Extensions.Time.Testing.FakeTimeProvider(Now));

    private static (GameClient Client, List<(uint Header, byte[] Payload)> Sent) Player(int id, string name, UserAccess? access = null) =>
        HabbiconTestSupport.Client(new Habbo { Id = id, Username = name, Access = access ?? UserAccess.Empty });

    private static byte[] Payload(UserClassification[] players)
    {
        var (client, sent) = HabbiconTestSupport.Client(new Habbo { Id = 9 });
        client.Send(new UserClassificationComposer([.. players]));

        return Assert.Single(sent).Payload;
    }
}
