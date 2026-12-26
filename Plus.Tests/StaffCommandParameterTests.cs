using System.Buffers.Binary;
using System.Data.Common;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Rooms.Chat.Commands.Moderator;
using Plus.HabboHotel.Users;
using Xunit;

namespace Plus.Tests;

public sealed class StaffCommandParameterTests
{
    [WiredChestDatabaseTheory]
    [InlineData("credits", -1)]
    [InlineData("duckets", 0)]
    [InlineData("diamonds", 5)]
    [InlineData("gotw", 103)]
    [InlineData("1001", 1001)]
    public async Task StaffGivePersistsBeforePublishingTheBalance(string name, int type)
    {
        using var db = new WiredChestDatabaseTests.Fixture();
        var (actor, sent) = Giver(100);
        var store = new UserMaintenanceStore(db.Database);
        var currency = UserCurrency.From(type)!.Value;
        Assert.True(store.TryWriteCurrency(actor.Id, currency, 90));
        using var services = new ServiceCollection().AddSingleton<IUserMaintenanceService>(
            new UserMaintenanceService(store, new AccountSessionGate(), new TestGameClientManager(_ => actor.Client))).BuildServiceProvider();
        var command = ActivatorUtilities.CreateInstance<GiveCommand>(services);
        var table = type == -1 ? "users" : "user_currencies";
        db.Connection.Execute($"CREATE TRIGGER reject_give AFTER UPDATE ON {table} FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='give failed'");
        await Assert.ThrowsAnyAsync<DbException>(() => command.Execute(actor.Client!, null!, actor, [name, "5"]));
        Assert.Equal(90, store.ReadCurrency(actor.Id, currency));
        Assert.Equal(100, Balance(actor, name));
        Assert.Empty(sent);

        db.Connection.Execute("DROP TRIGGER reject_give");
        await command.Execute(actor.Client!, null!, actor, [name, "5"]);
        Assert.Equal(105, store.ReadCurrency(actor.Id, currency));
        Assert.Equal(105, Balance(actor, name));
        var packet = Assert.Single(sent);

        if (type >= 0) {
            Assert.Equal(105, BinaryPrimitives.ReadInt32BigEndian(packet.Payload));
            Assert.Equal(5, BinaryPrimitives.ReadInt32BigEndian(packet.Payload.AsSpan(4)));
            Assert.Equal(type, BinaryPrimitives.ReadInt32BigEndian(packet.Payload.AsSpan(8)));
        }

        actor.CurrencyPersistenceUncertain = true;
        await command.Execute(actor.Client!, null!, actor, [name, "5"]);
        Assert.Equal(105, store.ReadCurrency(actor.Id, currency));
        Assert.Single(sent);
    }

    [Theory]
    [InlineData("credits", "-10")]
    [InlineData("credits", "0")]
    [InlineData("duckets", "-10")]
    [InlineData("duckets", "0")]
    [InlineData("diamonds", "-10")]
    [InlineData("gotw", "-10")]
    [InlineData("1001", "-10")]
    public async Task GiveRefusesAnAmountBelowOne(string type, string amount)
    {
        var (actor, sent) = Giver(100);

        await Give(actor).Execute(actor.Client!, null!, actor, [type, amount]);

        Assert.Equal(100, Balance(actor, type));
        Assert.Empty(sent);
    }

    [Theory]
    [InlineData("credits")]
    [InlineData("duckets")]
    [InlineData("diamonds")]
    [InlineData("gotw")]
    [InlineData("1001")]
    public async Task GiveRefusesAnAmountThatOverflowsTheBalance(string type)
    {
        var (actor, sent) = Giver(4870);

        await Give(actor).Execute(actor.Client!, null!, actor, [type, int.MaxValue.ToString()]);

        Assert.Equal(4870, Balance(actor, type));
        Assert.Empty(sent);
    }

    [Theory]
    [InlineData("credits")]
    [InlineData("duckets")]
    [InlineData("diamonds")]
    [InlineData("gotw")]
    [InlineData("1001")]
    public async Task GiveAcceptsAnAmountThatFillsTheBalanceExactly(string type)
    {
        var (actor, _) = Giver(int.MaxValue - 5);

        await Give(actor).Execute(actor.Client!, null!, actor, [type, "5"]);

        Assert.Equal(int.MaxValue, Balance(actor, type));
    }

    [Theory]
    [InlineData]
    [InlineData("-50")]
    [InlineData("0")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("soon")]
    public async Task MuteRefusesAMissingOrInvalidTimeBeforeTheDatabase(params string[] parameters)
    {
        var actor = new Habbo { Id = 1, Username = "actor", Access = EditorTestSupport.Access([PermissionKeys.ModerationMuteLimitOverride], 90) };
        var target = new Habbo { Id = 2, Username = "target", Access = EditorTestSupport.Access([], 50) };
        var (session, _) = HabbiconTestSupport.Client(actor);
        var (targetSession, targetSent) = HabbiconTestSupport.Client(target);
        target.Client = targetSession;

        await new MuteCommand(EditorTestSupport.UntouchableDatabase()).Execute(session, null!, target, parameters);

        Assert.Equal(0, target.TimeMuted);
        Assert.Empty(targetSent);
    }

    internal static GiveCommand Give(Habbo actor) => new(new UserMaintenanceService(new UserMaintenanceServiceTests.RecordingStore(),
        new AccountSessionGate(), new TestGameClientManager(_ => actor.Client)));

    private static (Habbo Actor, List<(uint Header, byte[] Payload)> Sent) Giver(int balance)
    {
        var actor = new Habbo
        {
            Id = 1,
            Username = "actor",
            Access = EditorTestSupport.Access([PermissionKeys.CommandGiveCoins, PermissionKeys.CommandGivePixels, PermissionKeys.CommandGiveDiamonds, PermissionKeys.CommandGiveGotw], 50),
            Credits = balance,
            Duckets = balance,
            Diamonds = balance,
            GotwPoints = balance
        };
        actor.Currencies[ActivityPointType.Emerald] = balance;
        var (session, sent) = HabbiconTestSupport.Client(actor);
        actor.Client = session;

        return (actor, sent);
    }

    private static int Balance(Habbo habbo, string type) => type switch
    {
        "credits" => habbo.Credits,
        "duckets" => habbo.Duckets,
        "diamonds" => habbo.Diamonds,
        "gotw" => habbo.GotwPoints,
        _ => habbo.Currencies[int.Parse(type)]
    };
}
