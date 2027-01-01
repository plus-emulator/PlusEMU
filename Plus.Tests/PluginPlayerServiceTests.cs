using System.Data;
using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using Plus.Communication.Flash;
using Plus.Communication.Packets.Outgoing;
using Plus.Core.FigureData;
using Plus.Database;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Moderation;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms.Chat.Filter;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.Clothing;
using Plus.HabboHotel.Users.Effects;
using Plus.HabboHotel.Users.Grants;
using Plus.HabboHotel.Users.Inventory;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Plugins;
using Plus.Tests.Plugins;
using Xunit;

namespace Plus.Tests;

/// <summary>The hotel services that plugins use to change a player, and the places in the game that tell plugins about a new look or motto.</summary>
public sealed class PluginPlayerServiceTests
{
    private readonly List<string> _writes = [];
    private readonly List<string> _progress = [];
    private readonly RecordingPluginEvents _events = new();
    private readonly GamePlugins _plugins = new();
    private readonly Habbo _habbo = new() { Id = 7, Username = "owner", Look = "hr-1", Gender = "M", Motto = "old", Clothing = new ClothingComponent(), Access = UserAccess.Empty };
    private readonly GameClient _client;
    private readonly List<(uint Header, byte[] Payload)> _sent;

    public PluginPlayerServiceTests()
    {
        _plugins.Attach(_events);
        (_client, _sent) = HabbiconTestSupport.Client(_habbo);
        _habbo.Client = _client;
        _plugins.PlayerLoggedIn(_habbo);
        _events.Forget();
    }

    private IDatabase Database() => Proxy<IDatabase>((_, _) => new PlacedFurniRoomTests.NoOpConnection(write: (sql, _) => _writes.Add(sql)));

    private UserProfileService Profiles(Func<string, string>? process = null) => Profiles(Proxy<IFigureDataManager>((method, args) => method switch
    {
        "ProcessFigure" => (process ?? (figure => figure))((string)args[0]!),
        "FilterFigure" => args[0],
        _ => throw new InvalidOperationException(method),
    }));

    private UserProfileService Profiles(IFigureDataManager figures) => new(
        figures,
        Proxy<IAchievementManager>((method, _) => Progress(method)),
        Proxy<IQuestManager>((method, _) => Progress(method)),
        Proxy<IWordFilterManager>((_, args) => ((string)args[0]!).Replace("bad", "***")),
        Database(), TimeProvider.System, null!,
        Proxy<IRewardTrackManager>((method, _) => Progress(method)),
        new AccountSessionGate(), null!, null!);

    private object? Progress(string method)
    {
        _progress.Add(method);

        return null;
    }

    [Fact]
    public async Task ALookThatThePlayerOwnsIsTakenWithoutRewardsForThePlayer()
    {
        Assert.True(await Profiles().SetLook(_client, "hr-2.hd-3", "f"));

        Assert.Equal("hr-2.hd-3", _habbo.Look);
        Assert.Single(_writes, sql => sql.Contains("look"));
        Assert.Contains(_sent, packet => packet.Header == ServerPacketHeader.AvatarAspectUpdateComposer);
        Assert.Empty(_progress);
        Assert.Equal(["changed 7 owner hr-2.hd-3 F old"], _events.Seen);
    }

    [Fact]
    public async Task ALookIsTheSameWhenOnlyTheOrderOfItsPartsDiffers()
    {
        Assert.True(await Profiles(_ => "hd-3.hr-2").SetLook(_client, "hr-2.hd-3", "M"));

        Assert.Equal("hd-3.hr-2", _habbo.Look);
    }

    [Fact]
    public async Task ALookWithClothesThePlayerDoesNotOwnIsRefused()
    {
        Assert.False(await Profiles(_ => "hr-9.hd-3").SetLook(_client, "hr-2.hd-3", "M"));
        Assert.False(await Profiles().SetLook(_client, "hr-2.hd-3", "X"));
        _habbo.Clothing = null;
        Assert.False(await Profiles().SetLook(_client, "hr-2.hd-3", "M"));

        Assert.Equal("hr-1", _habbo.Look);
        Assert.Empty(_writes);
        Assert.Empty(_sent);
        Assert.Empty(_events.Seen);
    }

    [Fact]
    public async Task TheRealFigureCheckTakesALookInAnyFormAndRefusesClothesThePlayerMayNotWear()
    {
        var figures = new FigureDataManager(NullLogger<FigureDataManager>.Instance);
        figures.Init();
        var profiles = Profiles(figures);

        Assert.True(await profiles.SetLook(_client, "hd-180-1.ch-215-66.lg-270-82", "M"));
        Assert.True(await profiles.SetLook(_client, "HD-180.ch-215.lg-270.", "M"));
        Assert.False(await profiles.SetLook(_client, "hd-180-1.ch-3438-66.lg-270-82", "M"));

        Assert.Contains("ch-215-", _habbo.Look);
    }

    [Fact]
    public async Task FurniThatIsStoredStaysGivenWhenTellingThePlayerFails()
    {
        var created = new List<(int, uint, int)>();
        _habbo.Inventory = new InventoryComponent();
        ((Plus.Communication.Flash.FlashGameClient)_client).SendCallback = _ => throw new InvalidOperationException("the connection failed");

        Assert.True((await Grants(created).GiveFurni(7, 120, 2)).Succeeded);

        Assert.Equal([(7, 120u, 2)], created);
    }

    [Fact]
    public void AMuteAfterTheLogoutSaveIsWrittenAsForAPlayerWhoIsOffline()
    {
        var mutes = new List<(int, long)>();
        var store = Proxy<IModeratorActionStore>((_, args) =>
        {
            mutes.Add(((int)args[0]!, (long)args[1]!));

            return null;
        });
        var service = new ModeratorActionService(null!, Proxy<IModeratorUserLookup>((_, _) => _habbo), null!, null!, null!, store);
        _habbo.TimeMuted = 12;
        _habbo.CurrencyPersistenceUncertain = true;

        service.Mute(7, 600);

        Assert.Equal([(7, 600L)], mutes);
        Assert.Equal(12, _habbo.TimeMuted);
    }

    [Fact]
    public async Task AMottoFromThePluginIsCleanedAndFilteredLikeTheMottoOfAPlayer()
    {
        _habbo.TimeMuted = 60;
        var profiles = Profiles();

        await profiles.SetMotto(_client, "  a bad day ");
        await profiles.SetMotto(_client, "again");

        Assert.Equal("again", _habbo.Motto);
        Assert.Equal(2, _writes.Count(sql => sql.Contains("motto")));
        Assert.Empty(_progress);
        Assert.Equal(["changed 7 owner hr-1 M a *** day", "changed 7 owner hr-1 M again"], _events.Seen);
    }

    [Fact]
    public void AChangeOfLookOrMottoByThePlayerIsToldToPlugins()
    {
        var profiles = Profiles();

        profiles.UpdateFigure(_client, new FigureUpdateRequest("M", "hr-5"));
        profiles.ChangeMotto(_client, "hey");
        profiles.ApplyMannequin(_client, new FigureUpdateRequest("F", "hr-6"));

        Assert.Equal(["changed 7 owner hr-5 M old", "changed 7 owner hr-5 M hey", "changed 7 owner hr-6 F hey"], _events.Seen);
    }

    [Fact]
    public void TheClientOfThePlayerGetsTheNewLookOfAMannequin()
    {
        Profiles().ApplyMannequin(_client, new FigureUpdateRequest("f", "hr-6"));

        var body = new FlashIncomingPacket { Buffer = Assert.Single(_sent, packet => packet.Header == ServerPacketHeader.AvatarAspectUpdateComposer).Payload };
        Assert.Equal("hr-6", body.ReadString());
        Assert.Equal("F", body.ReadString());
    }

    [Fact]
    public void AnEffectIsAddedToTheEffectsOfThePlayerAsAPurchaseAddsIt()
    {
        var added = new List<string>();
        var store = Proxy<IAvatarEffectStore>((method, args) =>
        {
            added.Add(method);

            return method == "Create" ? new AvatarEffect(55, (int)args[2]!, (int)args[3]!, (double)args[4]!, false, null, 1) : null;
        });
        var service = new AvatarEffectService(TimeProvider.System, store, Database());
        _habbo.Effects = new EffectsComponent(TimeProvider.System);
        _habbo.Effects.Init(_habbo);

        Assert.True(service.Give(_client, 7, 600));
        Assert.True(service.Give(_client, 7, 600));

        Assert.Equal(["Create", "AddQuantity"], added);
        var effect = _habbo.Effects.GetEffectNullable(7)!;
        Assert.Equal((600d, 2, false), (effect.Duration, effect.Quantity, effect.Activated));
        Assert.Equal(2, _sent.Count(packet => packet.Header == ServerPacketHeader.AvatarEffectAddedComposer));
    }

    [Fact]
    public void AnEffectNeedsTheEffectsOfThePlayerLoaded()
    {
        var service = new AvatarEffectService(TimeProvider.System, Proxy<IAvatarEffectStore>((method, _) => throw new InvalidOperationException(method)), Database());

        Assert.False(service.Give(_client, 7, 600));
        Assert.Empty(_sent);
    }

    private UserGrantService Grants(List<(int Owner, uint Definition, int Amount)> created)
    {
        var definitions = new Dictionary<uint, ItemDefinition>
        {
            [120] = Definition(120, gift: true),
            [121] = Definition(121, gift: false),
            [122] = Definition(122, gift: true, InteractionType.Teleport),
        };
        var store = Proxy<IUserGrantStore>((method, args) => method switch
        {
            "UserExists" => (int)args[0]! is 7 or 8,
            "Apply" => ((Func<IDbConnection, IDbTransaction, List<Item>>)args[1]!)(null!, null!),
            _ => throw new InvalidOperationException(method)
        });
        var clients = Proxy<IGameClientManager>((method, args) => method == "GetClientByUserId" && (int)args[0]! == 7 ? _client : null);
        var items = Proxy<IItemFactory>((method, args) =>
        {
            if (method != "CreateMultipleItems" || args[3] is not int owner) {
                throw new InvalidOperationException(method);
            }

            var definition = (ItemDefinition)args[2]!;
            var amount = (int)args[5]!;
            created.Add((owner, definition.Id, amount));

            return Enumerable.Range(0, amount).Select(index => new Item { Id = (uint)(900 + created.Count * 10 + index), OwnerId = (uint)owner, Definition = definition }).ToList();
        });

        return new(store, new AccountSessionGate(), clients, Proxy<IItemDataManager>((_, _) => definitions), null!, null!, items);
    }

    private static ItemDefinition Definition(uint id, bool gift, InteractionType interaction = InteractionType.None) => new()
    {
        Id = id,
        AllowGift = gift,
        ProductType = "s",
        Type = ItemType.Floor,
        InteractionType = interaction,
        ItemName = "",
        PublicName = "",
        VendingIds = [],
        AdjustableHeights = [],
    };

    [Fact]
    public async Task FurniGoesToTheInventoryOfAPlayerWhoIsOnline()
    {
        var created = new List<(int, uint, int)>();
        _habbo.Inventory = new InventoryComponent();

        Assert.True((await Grants(created).GiveFurni(7, 120, 3)).Succeeded);

        Assert.Equal([(7, 120u, 3)], created);
        Assert.Equal(3, _habbo.Inventory.Furniture.AllItems.Count(item => item.Definition.Id == 120));
        Assert.Equal(3, _sent.Count(packet => packet.Header == ServerPacketHeader.FurniListNotificationComposer));
        Assert.Contains(_sent, packet => packet.Header == ServerPacketHeader.FurniListUpdateComposer);
    }

    [Fact]
    public async Task AFullDonationSendsAnInventoryUpdateAfterEveryHundredItems()
    {
        _habbo.Inventory = new InventoryComponent();
        Assert.True((await Grants([]).GiveFurni(7, 120, 500, limit: SelfDonationService.MaxAmount)).Succeeded);

        var batch = Enumerable.Repeat(ServerPacketHeader.FurniListNotificationComposer, 100).Append(ServerPacketHeader.FurniListUpdateComposer);
        Assert.Equal(Enumerable.Repeat(batch, 5).SelectMany(headers => headers), _sent.Select(packet => packet.Header));
        Assert.Equal(500, _habbo.Inventory.Furniture.AllItems.Count());
    }

    [Fact]
    public async Task FurniForAPlayerWhoIsOfflineIsStored()
    {
        var created = new List<(int, uint, int)>();

        Assert.True((await Grants(created).GiveFurni(8, 120, 2)).Succeeded);

        Assert.Equal([(8, 120u, 2)], created);
        Assert.Empty(_sent);
    }

    [Theory]
    [InlineData(9, 120u, 1, GrantOutcome.UserNotFound)]
    [InlineData(8, 999u, 1, GrantOutcome.UnknownFurniture)]
    [InlineData(8, 121u, 1, GrantOutcome.FurnitureNotGrantable)]
    [InlineData(8, 122u, 1, GrantOutcome.FurnitureNotGrantable)]
    [InlineData(8, 120u, 0, GrantOutcome.InvalidPayload)]
    [InlineData(8, 120u, 101, GrantOutcome.InvalidPayload)]
    public async Task FurniFollowsTheRulesOfABundle(int user, uint definition, int amount, string code)
    {
        var created = new List<(int, uint, int)>();

        Assert.Equal(code, (await Grants(created).GiveFurni(user, definition, amount)).Code);

        Assert.Empty(created);
    }

    [Fact]
    public void APluginMutesAPlayerWhoIsOnlineOrOffline()
    {
        var mutes = new List<(int, long)>();
        var store = Proxy<IModeratorActionStore>((method, args) =>
        {
            mutes.Add(((int)args[0]!, (long)args[1]!));

            return null;
        });
        var users = Proxy<IModeratorUserLookup>((method, args) => method == "GetById" && (int)args[0]! == 7 ? _habbo : null);
        var service = new ModeratorActionService(null!, users, null!, null!, null!, store);

        service.Mute(7, 600);
        service.Mute(8, 120);

        Assert.Equal([(7, 600L), (8, 120L)], mutes);
        Assert.Equal(600, _habbo.TimeMuted);
    }

    private static T Proxy<T>(Func<string, object?[], object?> call) where T : class
    {
        var proxy = DispatchProxy.Create<T, DefaultProxy>();
        ((DefaultProxy)(object)proxy).Call = call;

        return proxy;
    }

    public class DefaultProxy : DispatchProxy
    {
        public Func<string, object?[], object?> Call = null!;

        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            Call(method!.Name, args!) ?? (method.ReturnType.IsValueType && method.ReturnType != typeof(void) ? Activator.CreateInstance(method.ReturnType) : null);
    }
}
