using Microsoft.Extensions.Logging.Abstractions;
using Plus.Communication.Flash;
using Plus.Communication.Packets.Outgoing;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Moderation;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Effects;
using Plus.HabboHotel.Users.Grants;
using Plus.HabboHotel.Users.Inventory;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Plugin.Protocol;
using Plus.Plugins;
using Xunit;

namespace Plus.Tests;

// The hotel side of the calls that plugins make to change a player. Player 7 is online in the room, player 8 exists offline.
public partial class PlacedFurniRoomTests
{
    private static readonly DateTimeOffset BridgeNow = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private IPluginEnvironment ActionBridge(IUserGrantService? grants = null, IUserProfileService? looks = null, IModeratorActionService? moderation = null,
        IModerationManager? bans = null, IAvatarEffectService? effects = null, IFurnitureInventoryLoader? inventories = null, IInventoryClearService? inventoryDelete = null) =>
        new HotelPluginEnvironment(HotelCommands(), Proxy<IGameClientManager>((method, args) => method == "GetClientByUserId" && (int)args[0]! == 7 ? _client : null),
            new BridgeValues(), new BridgeValues(), NullLoggerFactory.Instance, grants: grants, looks: looks, moderation: moderation, bans: bans, effects: effects,
            inventories: inventories, users: Proxy<IModeratorUserLookup>((method, args) => method switch
            {
                "GetById" => (int)args[0]! == 7 ? _client.GetHabbo() : null,
                "GetUsername" => (int)args[0]! switch { 7 => "owner", 8 => "offline", _ => null },
                _ => throw new InvalidOperationException(method),
            }), clock: new FixedTimeProvider(BridgeNow))
        {
            InventoryDelete = inventoryDelete,
        };

    [Fact]
    public async Task TheHotelGivesFurniThroughTheGrantService()
    {
        var calls = new List<string>();
        var grants = Proxy<IUserGrantService>((method, args) =>
        {
            calls.Add($"{method} {args[0]} {args[1]} {args[2]}");

            return Task.FromResult((uint)args[1]! switch
            {
                404 => GrantOutcome.Fail(GrantOutcome.UnknownFurniture),
                403 => GrantOutcome.Fail(GrantOutcome.FurnitureNotGrantable),
                _ => (int)args[0]! == 9 ? GrantOutcome.Fail(GrantOutcome.UserNotFound) : GrantOutcome.Success(new { }),
            });
        });
        var bridge = ActionBridge(grants: grants);

        Assert.Equal(CallStatus.Ok, (await bridge.GiveFurniAsync(8, 120, 3)).Status);
        Assert.Equal(new CallOutcome(CallStatus.Invalid, "The hotel has no furni with this definition id."), await bridge.GiveFurniAsync(8, 404, 1));
        Assert.Equal(new CallOutcome(CallStatus.Invalid, "The hotel does not give this furni."), await bridge.GiveFurniAsync(8, 403, 1));
        Assert.Equal(CallStatus.NotFound, (await bridge.GiveFurniAsync(9, 120, 1)).Status);

        Assert.Equal(["GiveFurni 8 120 3", "GiveFurni 8 404 1", "GiveFurni 8 403 1", "GiveFurni 9 120 1"], calls);
    }

    [Fact]
    public async Task FurniForAPlayerIdOfZeroOrBelowIsNotFound()
    {
        var grants = Proxy<IUserGrantService>((method, _) => throw new InvalidOperationException(method));
        var bridge = ActionBridge(grants: grants);

        Assert.Equal(CallStatus.NotFound, (await bridge.GiveFurniAsync(0, 120, 1)).Status);
        Assert.Equal(CallStatus.NotFound, (await bridge.GiveFurniAsync(-5, 120, 1)).Status);
    }

    [Fact]
    public async Task PluginsGetTheGenderInCapitalsFromProfilesAndCommands()
    {
        EnterAsOwner();
        _client.GetHabbo().Gender = "f";
        var commands = HotelCommands();
        var bridge = HotelBridge(commands);
        var players = new List<PlayerSnapshot>();
        bridge.Execute = (_, _, player, _) =>
        {
            players.Add(player);

            return true;
        };
        bridge.TryAddCommand("levels", new("top", "", "", ""), out _);

        Assert.True(await commands.Parse(_client, ":top"));

        Assert.Equal("F", Assert.Single(players).Gender);
        Assert.Equal("F", Assert.Single(await ((IPluginEnvironment)bridge).ProfilesAsync([7], "")).Player.Gender);
    }

    [Fact]
    public async Task TheHotelChangesTheLookAndMottoOfAPlayerWhoIsOnline()
    {
        var calls = new List<string>();
        var looks = Proxy<IUserProfileService>((method, args) =>
        {
            Assert.Same(_client, args[0]);
            calls.Add($"{method} {string.Join(" ", args.Skip(1))}");

            return method == "SetLook" ? Task.FromResult(!((string)args[1]!).Contains("nope")) : Task.CompletedTask;
        });
        var bridge = ActionBridge(looks: looks);

        Assert.Equal(CallStatus.Ok, (await bridge.SetLookAsync(7, "hr-1", "M")).Status);
        Assert.Equal(CallStatus.Invalid, (await bridge.SetLookAsync(7, "hr-nope", "M")).Status);
        Assert.Equal(CallStatus.Ok, (await bridge.SetMottoAsync(7, "hello")).Status);
        Assert.Equal(new CallOutcome(CallStatus.NotFound, "The player is not online."), await bridge.SetLookAsync(8, "hr-1", "M"));
        Assert.Equal(CallStatus.NotFound, (await bridge.SetMottoAsync(8, "hello")).Status);

        Assert.Equal(["SetLook hr-1 M", "SetLook hr-nope M", "SetMotto hello"], calls);
    }

    [Fact]
    public async Task TheHotelGivesAnEffectToAPlayerWhoIsOnline()
    {
        var loaded = true;
        var calls = new List<string>();
        var effects = Proxy<IAvatarEffectService>((method, args) =>
        {
            calls.Add($"{method} {args[1]} {args[2]}");

            return loaded;
        });
        var bridge = ActionBridge(effects: effects);

        Assert.Equal(CallStatus.Ok, (await bridge.GiveEffectAsync(7, 12, 600)).Status);
        loaded = false;
        Assert.Equal(CallStatus.Unavailable, (await bridge.GiveEffectAsync(7, 12, 600)).Status);
        Assert.Equal(CallStatus.NotFound, (await bridge.GiveEffectAsync(8, 12, 600)).Status);

        Assert.Equal(["Give 12 600", "Give 12 600"], calls);
    }

    [Fact]
    public async Task TheHotelShowsAnEffectOnTheAvatarToEveryoneInTheRoomWithoutTheInventory()
    {
        var avatar = ExecutorActor(2, 1);
        _client.GetHabbo().Client = _client;
        var effects = AvatarEffects(TimeProvider.System);
        AddLeaver(out var visitor);
        var bridge = ActionBridge();
        _client.Packets.Clear();
        visitor.Packets.Clear();

        Assert.Equal(CallStatus.Ok, (await bridge.ShowEffectAsync(7, 1001)).Status);

        Assert.Equal(1001, avatar.CurrentEffect);
        Assert.Equal([1001], EffectsSent(_client.Packets));
        Assert.Equal([1001], EffectsSent(visitor.Packets));
        Assert.Empty(effects.GetAllEffects);
        Assert.DoesNotContain(ServerPacketHeader.AvatarEffectAddedComposer, _client.Sent);

        Assert.Equal(CallStatus.Ok, (await bridge.ShowEffectAsync(7, 0)).Status);

        Assert.Equal(0, avatar.CurrentEffect);
        Assert.Equal([1001, 0], EffectsSent(visitor.Packets));
    }

    [Fact]
    public async Task AnEffectThatAPluginShowedEndsWhenTheAvatarLeavesTheRoom()
    {
        ExecutorActor(2, 1);
        _client.GetHabbo().Client = _client;
        var effects = AvatarEffects(TimeProvider.System);
        var bridge = ActionBridge();

        Assert.Equal(CallStatus.Ok, (await bridge.ShowEffectAsync(7, 1001)).Status);
        _room.GetRoomUserManager().RemoveUserFromRoom(_client, true, false);

        Assert.Equal(0, effects.CurrentEffect);
    }

    [Fact]
    public async Task AnEffectNeedsAPlayerWhoIsOnlineAndInARoom()
    {
        var bridge = ActionBridge();
        AvatarEffects(TimeProvider.System);

        Assert.Equal(new CallOutcome(CallStatus.Invalid, "The player is not in a room."), await bridge.ShowEffectAsync(7, 1001));
        Assert.Equal(CallStatus.NotFound, (await bridge.ShowEffectAsync(8, 1001)).Status);
    }

    [Fact]
    public async Task TheHotelKicksAPlayerOutOfTheRoomWithTheReason()
    {
        ExecutorActor(2, 1);
        _client.GetHabbo().Client = _client;
        var moderation = new ModeratorActionService(Proxy<IGameClientManager>((method, args) => method == "GetClientByUserId" && (int)args[0]! == 7 ? _client : null),
            null!, null!, null!, null!, null!);
        var bridge = ActionBridge(moderation: moderation);
        _client.Packets.Clear();

        Assert.Equal(CallStatus.Ok, (await bridge.KickAsync(7, "Too loud.")).Status);

        Assert.Null(_room.GetRoomUserManager().GetRoomUserByHabbo(7));
        Assert.Contains(ServerPacketHeader.BroadcastMessageAlertComposer, _client.Sent);
        Assert.Equal(new CallOutcome(CallStatus.Invalid, "The player is not in a room."), await bridge.KickAsync(7, ""));
        Assert.Equal(CallStatus.NotFound, (await bridge.KickAsync(8, "")).Status);
    }

    [Fact]
    public async Task TheHotelMutesAPlayerWhoIsOnlineOrOffline()
    {
        var calls = new List<string>();
        var moderation = Proxy<IModeratorActionService>((method, args) =>
        {
            calls.Add($"{method} {args[0]} {args[1]}");

            return null;
        });
        var bridge = ActionBridge(moderation: moderation);

        Assert.Equal(CallStatus.Ok, (await bridge.MuteAsync(7, 600)).Status);
        Assert.Equal(CallStatus.Ok, (await bridge.MuteAsync(8, 60)).Status);
        Assert.Equal(CallStatus.NotFound, (await bridge.MuteAsync(9, 60)).Status);

        Assert.Equal(["Mute 7 600", "Mute 8 60"], calls);
    }

    [Fact]
    public async Task TheHotelBansThroughItsBanService()
    {
        var bans = new List<string>();
        var manager = Proxy<IModerationManager>((method, args) =>
        {
            bans.Add($"{method} {args[0]} {args[1]} {args[2]} {args[3]} {args[4]}");

            return Task.CompletedTask;
        });
        var bridge = ActionBridge(bans: manager);

        Assert.Equal(CallStatus.Ok, (await bridge.BanAsync("keeper", 7, 3600, "cheating")).Status);
        Assert.Equal(CallStatus.Ok, (await bridge.BanAsync("keeper", 8, 60, "")).Status);
        Assert.Equal(CallStatus.NotFound, (await bridge.BanAsync("keeper", 9, 60, "x")).Status);

        Assert.Equal(
        [
            $"BanAccount plugin:keeper 7 owner cheating {BridgeNow.AddHours(1)}",
            $"BanAccount plugin:keeper 8 offline No reason specified. {BridgeNow.AddMinutes(1)}",
        ], bans);
    }

    [Fact]
    public void TheHotelShowsABubbleToAPlayerWhoIsOnline()
    {
        var bridge = ActionBridge();
        _client.Packets.Clear();

        Assert.Equal(CallStatus.Ok, bridge.Bubble(7, "Level up!", "https://hotel.example/level.png"));
        Assert.Equal(CallStatus.NotFound, bridge.Bubble(8, "Level up!", ""));

        var (header, body) = Assert.Single(_client.Packets);
        Assert.Equal(ServerPacketHeader.RoomNotificationComposer, header);
        var packet = new FlashIncomingPacket { Buffer = body };
        packet.ReadString();
        var values = Enumerable.Range(0, packet.ReadInt()).Select(_ => (packet.ReadString(), packet.ReadString())).ToDictionary();
        Assert.Equal(new Dictionary<string, string> { ["display"] = "BUBBLE", ["message"] = "Level up!", ["image"] = "https://hotel.example/level.png" }, values);
    }

    [Fact]
    public async Task TheHotelCountsTheFurniOfAPlayerOnlineAndOffline()
    {
        var definition = Furni(120, InteractionType.None, WiredBoxType.None).Definition;
        definition.Id = 120;
        var other = Furni(121, InteractionType.None, WiredBoxType.None).Definition;
        other.Id = 121;
        _client.GetHabbo().Inventory = new InventoryComponent
        {
            Furniture = new FurnitureInventoryComponent([new() { Id = 1, Definition = definition }, new() { Id = 2, Definition = definition }, new() { Id = 3, Definition = other }], []),
        };
        var loads = new List<int>();
        var inventories = Proxy<IFurnitureInventoryLoader>((_, args) =>
        {
            loads.Add((int)args[0]!);

            return Task.FromResult<IReadOnlyList<InventoryItem>>([new() { Id = 4, Definition = definition }]);
        });
        var bridge = ActionBridge(inventories: inventories);

        Assert.Equal(((CallOutcome)CallStatus.Ok, 2), await bridge.CountFurniAsync(7, 120));
        Assert.Equal(((CallOutcome)CallStatus.Ok, 1), await bridge.CountFurniAsync(8, 120));
        Assert.Equal(CallStatus.NotFound, (await bridge.CountFurniAsync(9, 120)).Outcome.Status);

        Assert.Equal([8], loads);
    }

    [Fact]
    public async Task TheHotelDeletesInventoryFurniOfAPlayerWhoIsOnline()
    {
        var calls = new List<string>();
        var service = Proxy<IInventoryClearService>((method, args) =>
        {
            var ids = (IReadOnlyCollection<uint>)args[1]!;
            calls.Add($"{method} {((GameClient)args[0]!).GetHabbo().Id} {string.Join(",", ids)}");

            return !ids.Contains(99u);
        });
        var bridge = ActionBridge(inventoryDelete: service);

        Assert.Equal(((CallOutcome)CallStatus.Ok, true), await bridge.DeleteFurniAsync(7, [1, 2]));
        Assert.Equal(((CallOutcome)CallStatus.Ok, false), await bridge.DeleteFurniAsync(7, [99]));
        Assert.Equal(CallStatus.NotFound, (await bridge.DeleteFurniAsync(8, [3])).Outcome.Status);
        Assert.Equal(CallStatus.Unavailable, (await ActionBridge().DeleteFurniAsync(7, [1])).Outcome.Status);

        Assert.Equal(["TryDelete 7 1,2", "TryDelete 7 99"], calls);
    }
}
