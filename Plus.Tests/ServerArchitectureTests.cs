using System.Data;
using System.Reflection;
using Plus.Communication.Abstractions;
using Plus.Communication.Flash;
using Plus.Communication.Nitro;
using Plus.Communication.Packets;
using Plus.Database;
using Plus.HabboHotel;
using Plus.HabboHotel.Games.SnowStorm.Simulation;
using Plus.Plugin;
using Plus.Plugin.Contract;
using Plus.Plugin.Protocol;
using Plus.PluginHost;
using Xunit;

namespace Plus.Tests;

public sealed class ServerArchitectureTests
{
    [Theory]
    [InlineData(typeof(SnowStormArena), "Plus.Domain")]
    [InlineData(typeof(ConnectionAdmission), "Plus.Transport")]
    [InlineData(typeof(FlashIncomingPacket), "Plus.Protocol")]
    [InlineData(typeof(IDatabase), "Plus.Database")]
    [InlineData(typeof(IGame), "Plus.Game", "Plus.Domain", "Plus.Protocol", "Plus.Transport", "Plus.Database", "Plus.Plugin.Sdk", "Plus.Plugin.Protocol")]
    [InlineData(typeof(IPacketEvent), "Plus.Handlers", "Plus.Game", "Plus.Domain", "Plus.Protocol", "Plus.Transport")]
    [InlineData(typeof(PluginBase), "Plus.Plugin.Sdk")]
    [InlineData(typeof(FrameConnection), "Plus.Plugin.Protocol")]
    [InlineData(typeof(MessageContract), "Plus.Plugin.Contract", "Plus.Plugin.Sdk")]
    [InlineData(typeof(PluginHostProgram), "Plus.PluginHost", "Plus.Plugin.Sdk", "Plus.Plugin.Protocol")]
    public void ModulesOnlyReferenceTheirAllowedPlusDependencies(Type representative, string module, params string[] allowed)
    {
        Assert.Equal(module, representative.Assembly.GetName().Name);

        var emulator = typeof(Program).Assembly.GetName().Name;
        var dependencies = References(representative)
            .Where(name => name == emulator || name.StartsWith("Plus.", StringComparison.Ordinal));

        Assert.All(dependencies, dependency => Assert.Contains(dependency, allowed));
    }

    [Theory]
    [InlineData(typeof(IGame))]
    [InlineData(typeof(Core.Settings.ISettingsManager))]
    [InlineData(typeof(Core.Settings.SettingsManager))]
    [InlineData(typeof(HabboHotel.Achievements.AchievementManager))]
    [InlineData(typeof(HabboHotel.Ambassadors.AmbassadorsManager))]
    [InlineData(typeof(HabboHotel.Badges.BadgeManager))]
    [InlineData(typeof(HabboHotel.Bots.BotManager))]
    [InlineData(typeof(HabboHotel.Cache.CacheManager))]
    [InlineData(typeof(HabboHotel.Camera.CameraService))]
    [InlineData(typeof(HabboHotel.Campaigns.CampaignStore))]
    [InlineData(typeof(HabboHotel.Catalog.CatalogPurchaseService))]
    [InlineData(typeof(HabboHotel.Catalog.Marketplace.MarketplaceManager))]
    [InlineData(typeof(HabboHotel.Crafting.CraftingService))]
    [InlineData(typeof(HabboHotel.Earnings.IncomeRewardService))]
    [InlineData(typeof(HabboHotel.Friends.MessengerCommunicationService))]
    [InlineData(typeof(HabboHotel.GameClients.GameClient))]
    [InlineData(typeof(HabboHotel.Games.SnowStorm.SnowStormManager))]
    [InlineData(typeof(HabboHotel.Groups.GroupManager))]
    [InlineData(typeof(HabboHotel.Habbicons.HabbiconService))]
    [InlineData(typeof(HabboHotel.Help.SafetyQuizService))]
    [InlineData(typeof(HabboHotel.Items.ItemDataManager))]
    [InlineData(typeof(HabboHotel.Items.Wired.WiredStackEngine))]
    [InlineData(typeof(HabboHotel.LandingView.LandingViewManager))]
    [InlineData(typeof(HabboHotel.Moderation.ModerationManager))]
    [InlineData(typeof(HabboHotel.Navigator.NavigatorManager))]
    [InlineData(typeof(HabboHotel.Permissions.AccessControl))]
    [InlineData(typeof(HabboHotel.Quests.QuestManager))]
    [InlineData(typeof(HabboHotel.Recycler.RecyclerService))]
    [InlineData(typeof(HabboHotel.Rewards.RewardManager))]
    [InlineData(typeof(HabboHotel.Rooms.RoomManager))]
    [InlineData(typeof(HabboHotel.Subscriptions.ClubMembershipService))]
    [InlineData(typeof(HabboHotel.Talents.TalentTrackManager))]
    [InlineData(typeof(HabboHotel.Users.Habbo))]
    [InlineData(typeof(HabboHotel.Users.Authentication.SsoLoginService))]
    [InlineData(typeof(Communication.Packets.Outgoing.Handshake.UserObjectComposer))]
    [InlineData(typeof(Communication.Packets.Outgoing.Rooms.Session.RoomReadyComposer))]
    public void GameplayServicesAndComposersBelongToGame(Type type)
    {
        Assert.Equal("Plus.Game", type.Assembly.GetName().Name);
    }

    [Theory]
    [InlineData(typeof(IGame))]
    [InlineData(typeof(IPacketEvent))]
    public void GameAndHandlersStayIndependentOfTheExecutableAndServerHosts(Type representative)
    {
        var emulator = typeof(Program).Assembly.GetName().Name;
        Assert.DoesNotContain(References(representative), name => name == emulator
            || name == "NetCoreServer"
            || name.StartsWith("Microsoft.AspNetCore.Hosting", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.AspNetCore.Server", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(typeof(IPacketEvent))]
    [InlineData(typeof(Communication.Packets.Incoming.Handshake.SSOTicketEvent))]
    [InlineData(typeof(PacketManager))]
    public void PacketDispatchBelongsToHandlers(Type type)
    {
        Assert.Equal("Plus.Handlers", type.Assembly.GetName().Name);
    }

    [Fact]
    public void KestrelIsTheOnlyNitroListener()
    {
        var listeners = typeof(Program).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && type.IsAssignableTo(typeof(INitroServer)));

        Assert.Equal(typeof(KestrelNitroServer), Assert.Single(listeners));
    }

    [Theory]
    [InlineData(typeof(TcpSessionProxy))]
    [InlineData(typeof(FlashServer))]
    [InlineData(typeof(KestrelNitroServer))]
    [InlineData(typeof(Communication.Http.WebServer))]
    [InlineData(typeof(Communication.RCON.RconConnection))]
    [InlineData(typeof(Communication.Worker.WorkerServer))]
    [InlineData(typeof(Core.ConsoleCommands))]
    [InlineData(typeof(PlusEnvironment))]
    public void ServerHostsStayInTheExecutable(Type type)
    {
        Assert.Same(typeof(Program).Assembly, type.Assembly);
    }

    [Theory]
    [InlineData(typeof(SnowStormArena))]
    [InlineData(typeof(ConnectionAdmission))]
    [InlineData(typeof(FlashIncomingPacket))]
    [InlineData(typeof(IPacketEvent))]
    public void RulesTransportProtocolAndHandlersStayIndependentOfSql(Type representative)
    {
        Assert.DoesNotContain(References(representative), name =>
            name == "Plus.Database"
            || name.StartsWith("System.Data", StringComparison.Ordinal)
            || name.StartsWith("Dapper", StringComparison.Ordinal)
            || name.StartsWith("MySql", StringComparison.Ordinal)
            || name == "Microsoft.Data.SqlClient");
    }

    [Fact]
    public void DomainHasNoNetworkDependencies()
    {
        Assert.DoesNotContain(References(typeof(SnowStormArena)), name =>
            name.StartsWith("System.Net", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
            || name == "NetCoreServer");
    }

    [Fact]
    public void PacketHandlersStayOutOfGameAndTheHost()
    {
        var otherTypes = typeof(IGame).Assembly.GetTypes().Concat(typeof(Program).Assembly.GetTypes());
        Assert.DoesNotContain(otherTypes, typeof(IPacketEvent).IsAssignableFrom);
    }

    [Fact]
    public void PacketHandlersDoNotTakeDatabaseOrGlobalServicesInTheirConstructors()
    {
        var handlers = typeof(IPacketEvent).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IPacketEvent).IsAssignableFrom(type))
            .ToArray();

        Assert.NotEmpty(handlers);
        Assert.All(handlers, handler =>
        {
            var parameters = handler.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .SelectMany(constructor => constructor.GetParameters());

            Assert.DoesNotContain(parameters, parameter =>
                typeof(IDatabase).IsAssignableFrom(parameter.ParameterType)
                || typeof(IDbConnection).IsAssignableFrom(parameter.ParameterType)
                || typeof(IDbTransaction).IsAssignableFrom(parameter.ParameterType)
                || typeof(IDbCommand).IsAssignableFrom(parameter.ParameterType)
                || typeof(System.Data.Common.DbDataSource).IsAssignableFrom(parameter.ParameterType)
                || typeof(IGame).IsAssignableFrom(parameter.ParameterType)
                || typeof(IPlusEnvironment).IsAssignableFrom(parameter.ParameterType)
                || typeof(IServiceProvider).IsAssignableFrom(parameter.ParameterType));
        });
    }

    private static IEnumerable<string> References(Type type) =>
        type.Assembly.GetReferencedAssemblies().Select(reference => reference.Name!);
}
