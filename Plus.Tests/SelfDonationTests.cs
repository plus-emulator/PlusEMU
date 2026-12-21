using System.Buffers.Binary;
using Plus.Communication.Packets.Incoming.Help;
using Plus.Communication.Packets.Incoming.Rooms.Furni.Wired;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Grants;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Xunit;

namespace Plus.Tests;

public class SelfDonationTests
{
    private readonly List<(int UserId, uint DefinitionId, int Amount)> _given = [];
    private GrantOutcome _outcome = GrantOutcome.Success(new { });

    [Fact]
    public async Task AllowedUserGetsTheFloorFurniOfTheSpriteId()
    {
        Assert.Equal(SelfDonationResult.Success, await Donate(Allowed(), false, 3000, 3));
        Assert.Equal([(7, 120u, 3)], _given);
    }

    [Fact]
    public async Task WallFlagPicksTheWallFurniThatSharesTheSpriteId()
    {
        Assert.Equal(SelfDonationResult.Success, await Donate(Allowed(), true, 3000, 1));
        Assert.Equal([(7, 121u, 1)], _given);
    }

    [Fact]
    public async Task AmountsAboveOneGrantAreGivenInFullGrants()
    {
        Assert.Equal(SelfDonationResult.Success, await Donate(Allowed(), false, 3000, SelfDonationService.MaxAmount));
        Assert.Equal(SelfDonationService.MaxAmount, _given.Sum(given => given.Amount));
        Assert.All(_given, given => Assert.InRange(given.Amount, 1, GrantBundle.MaxFurnitureAmount));
    }

    [Fact]
    public async Task UserWithoutThePermissionIsNotAllowed()
    {
        Assert.Equal(SelfDonationResult.NotAllowed, await Donate(Client([]), false, 3000, 1));
        Assert.Empty(_given);
    }

    [Theory]
    [InlineData(false, 3000, 0)]
    [InlineData(false, 3000, SelfDonationService.MaxAmount + 1)]
    [InlineData(false, 4000, 1)]
    [InlineData(true, 3001, 1)]
    public async Task BadAmountOrUnknownFurniFails(bool isWallItem, int spriteId, int amount)
    {
        Assert.Equal(SelfDonationResult.Failed, await Donate(Allowed(), isWallItem, spriteId, amount));
        Assert.Empty(_given);
    }

    [Fact]
    public async Task RefusedGrantFails()
    {
        _outcome = GrantOutcome.Fail(GrantOutcome.FurnitureNotGrantable);
        Assert.Equal(SelfDonationResult.Failed, await Donate(Allowed(), false, 3000, 1));
    }

    [Fact]
    public async Task HandlerReadsTheAirLayoutAndAnswersWithTheResultCode()
    {
        var (client, sent) = HabbiconTestSupport.Client(new Habbo { Id = 7 });
        var packet = HabbiconTestSupport.Incoming(true, 3000, "poster", 4, "");
        (bool, int, int)? asked = null;
        var donations = CatalogSnapshotTestSupport.Proxy<ISelfDonationService>((_, args) =>
        {
            asked = ((bool)args[1]!, (int)args[2]!, (int)args[4]!);

            return Task.FromResult(SelfDonationResult.NotAllowed);
        });

        await new SelfDonateItemEvent(donations).Parse(client, packet);

        Assert.Equal((true, 3000, 4), asked);
        Assert.False(packet.HasDataRemaining());
        var (header, payload) = Assert.Single(sent);
        Assert.Equal(ServerPacketHeader.SelfDonationResultComposer, header);
        Assert.Equal(1, BinaryPrimitives.ReadInt32BigEndian(payload));
    }

    [Fact]
    public async Task SanctionStatusRequestAnswersWithTheSanctionList()
    {
        var (client, sent) = HabbiconTestSupport.Client(new Habbo { Id = 7 });

        await new GetSanctionStatusEvent().Parse(client, HabbiconTestSupport.Incoming());

        var (header, payload) = Assert.Single(sent);
        Assert.Equal(ServerPacketHeader.SanctionStatusComposer, header);
        Assert.Equal(0, BinaryPrimitives.ReadInt32BigEndian(payload));
    }

    private Task<SelfDonationResult> Donate(GameClient client, bool isWallItem, int spriteId, int amount)
    {
        var definitions = new Dictionary<uint, ItemDefinition>
        {
            [120] = new() { Id = 120, SpriteId = 3000, Type = ItemType.Floor },
            [121] = new() { Id = 121, SpriteId = 3000, Type = ItemType.Wall },
            [122] = new() { Id = 122, SpriteId = 3001, Type = ItemType.Floor }
        };
        var itemData = CatalogSnapshotTestSupport.Proxy<IItemDataManager>((method, _) => method == "get_Items" ? definitions : throw new InvalidOperationException(method));
        var grants = CatalogSnapshotTestSupport.Proxy<IUserGrantService>((method, args) =>
        {
            Assert.Equal(nameof(IUserGrantService.GiveFurni), method);
            _given.Add(((int)args[0]!, (uint)args[1]!, (int)args[2]!));

            return Task.FromResult(_outcome);
        });

        return new SelfDonationService(grants, itemData, null!, null!).Donate(client, isWallItem, spriteId, "", amount);
    }

    private static GameClient Allowed() => Client([PermissionKeys.CatalogSelfDonation]);

    private static GameClient Client(string[] rights) => HabbiconTestSupport.Client(new Habbo { Id = 7, Access = EditorTestSupport.Access(rights) }).Client;
}
