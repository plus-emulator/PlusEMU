using Plus.Communication.Packets.Incoming.Talents;
using Plus.Communication.Packets.Outgoing.Handshake;
using Plus.Communication.Packets.Outgoing.Talents;
using Plus.Core.Settings;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.Helpers;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Talents;
using Plus.HabboHotel.Users;
using Xunit;

namespace Plus.Tests;

public sealed class HelperTalentTests
{
    internal static ISettingsManager NoHelpers { get; } = Settings(("helpers.enabled", "0"));

    private static readonly TalentTrackLevel[] Track =
    [
        new("helper", 0, "", "", [new(1, "ACH_A1", 5)]),
        new("helper", 1, "USE_GUIDE_TOOL", "", [new(1, "ACH_A2", 5)]),
        new("helper", 2, "JUDGE_CHAT_REVIEWS", "", [new(1, "ACH_A3", 5)]),
        new("citizenship", 0, "JUDGE_CHAT_REVIEWS", "", [])
    ];

    [Theory]
    [InlineData(0, false, false)]
    [InlineData(1, false, false)]
    [InlineData(2, true, false)]
    [InlineData(3, true, true)]
    public void TheHelperTrackGivesTheTools(int achieved, bool canHelp, bool canReviewChats) =>
        Assert.Equal(new(true, canHelp, canReviewChats), HelperPerks.Of(Player(achieved), Settings(), Track, Achievements()));

    [Fact]
    public void APermissionGivesATool()
    {
        var player = new Habbo { Access = UserAccess.Create([], [new(PermissionKeys.HelperTool, false)]) };
        Assert.Equal(new(true, true, false), HelperPerks.Of(player, Settings(), [], Achievements()));

        player.Access = UserAccess.Create([], [new(PermissionKeys.HelperChatReviews, false)]);
        Assert.Equal(new(true, false, true), HelperPerks.Of(player, Settings(), [], Achievements()));
    }

    [Fact]
    public void TheSettingsSwitchTheToolsOff()
    {
        Assert.Equal(default, HelperPerks.Of(Player(3), NoHelpers, Track, Achievements()));
        Assert.Equal(new(true, true, false), HelperPerks.Of(Player(3), Settings(("chat_reviews.enabled", "0")), Track, Achievements()));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(3, 2)]
    public async Task TheClientAsksForTheLevelOfATrack(int achieved, int level)
    {
        var (client, sent) = HabbiconTestSupport.Client(Player(achieved));
        var manager = CatalogSnapshotTestSupport.Proxy<IAchievementManager>((method, _) => method == "get_Achievements" ? Achievements() : throw new NotSupportedException(method));
        var service = new TalentTrackPresentationService(new TalentTrackPresentationTests.FixedTalents([.. Track]), manager, null!);

        await new GetTalentTrackLevelEvent(service).Parse(client, HabbiconTestSupport.Incoming("helper"));
        await new GetTalentTrackLevelEvent(service).Parse(client, HabbiconTestSupport.Incoming("other"));

        var (expected, packets) = HabbiconTestSupport.Client(null);
        expected.Send(new TalentTrackLevelComposer("helper", level, 2));
        Assert.Equal(packets.Select(packet => (packet.Header, Convert.ToHexString(packet.Payload))), sent.Select(packet => (packet.Header, Convert.ToHexString(packet.Payload))));
    }

    [Fact]
    public void AFinishedTrackLevelSendsTheNewTools()
    {
        var player = Player(2);
        player.Inventory = new() { Furniture = new([], []) };
        var (client, sent) = HabbiconTestSupport.Client(player);
        player.Client = client;
        var rewards = CatalogSnapshotTestSupport.Proxy<ITalentTrackRewardStore>((_, _) => Array.Empty<Plus.HabboHotel.Users.Inventory.Furniture.InventoryItem>());
        var service = new TalentTrackProgressionService(new TalentTrackPresentationTests.FixedTalents([.. Track.Take(2)]),
            CatalogSnapshotTestSupport.Proxy<Plus.HabboHotel.Items.IItemDataManager>((method, _) => throw new NotSupportedException(method)), rewards,
            Settings(("camera.enabled", "0")), Microsoft.Extensions.Logging.Abstractions.NullLogger<TalentTrackProgressionService>.Instance);

        service.Progress(player, Achievements());
        service.Progress(player, Achievements());

        var (expected, packets) = HabbiconTestSupport.Client(null);
        expected.Send(new UserPerksComposer(false, new(true, true, false)));
        Assert.Single(sent, message => message.Header == packets[0].Header);
        Assert.Equal(packets[0].Payload, sent.Last().Payload);
    }

    private static ISettingsManager Settings(params (string Key, string Value)[] values) => CatalogSnapshotTestSupport.Proxy<ISettingsManager>((_, args) =>
        values.FirstOrDefault(value => value.Key == (string)args[0]!).Value);

    private static Habbo Player(int achieved)
    {
        var habbo = new Habbo { Id = 7 };
        habbo.Achievements.TryAdd("ACH_A", new("ACH_A", achieved, achieved * 5));

        return habbo;
    }

    private static Dictionary<string, Achievement> Achievements()
    {
        var achievement = new Achievement { Id = 42, GroupName = "ACH_A" };
        achievement.AddLevel(new(1, 0, 0, 5));
        achievement.AddLevel(new(2, 0, 0, 10));
        achievement.AddLevel(new(3, 0, 0, 15));

        return new() { ["ACH_A"] = achievement };
    }
}
