using System.Linq.Expressions;
using Examples.BattlePass;
using Microsoft.Extensions.DependencyInjection;
using Plus.Plugin;
using Plus.Plugin.Testing;
using Xunit;
using BattlePassProgress = Examples.BattlePass.Progress;

namespace Plus.Tests.PluginTesting;

/// <summary>The battle pass example keeps the state of each online player in memory, so an XP gain reads no table and the state stays right.</summary>
public sealed class BattlePassStateTests
{
    private static readonly RoomInfo Lobby = new(new(1), "Lobby", new(99), "Owner");
    private static readonly Price GoldPassPrice = new(5, 25);
    private static readonly Price LevelPrice = new(5, 5);

    /// <summary>A hotel with the running season Winter. The tiers need 4, 10 and 20 XP; a line of chat gives 2 XP. Tier 1 gives 10 credits on the free track.</summary>
    private static async Task<FakeHotel> WithSeasonAsync()
    {
        var hotel = await FakeHotel.StartAsync<BattlePassPlugin>(options => options.Settings["example_season"] = "false");
        await hotel.Storage.Table<Season>().UpsertAsync(new Season { Id = 1, Name = "Winter", StartsAt = DateTime.UtcNow.AddDays(-1), EndsAt = DateTime.UtcNow.AddDays(30) });
        var tiers = hotel.Storage.Table<Tier>();
        await tiers.UpsertAsync(new Tier { SeasonId = 1, Level = 1, XpNeeded = 4 });
        await tiers.UpsertAsync(new Tier { SeasonId = 1, Level = 2, XpNeeded = 10 });
        await tiers.UpsertAsync(new Tier { SeasonId = 1, Level = 3, XpNeeded = 20 });
        await hotel.Storage.Table<Reward>().UpsertAsync(new Reward { SeasonId = 1, Level = 1, Slot = 0, Kind = RewardKind.Credits, Amount = 10 });
        await hotel.Services.GetRequiredService<SeasonCatalog>().LoadAsync();

        return hotel;
    }

    /// <summary>A player with the client part ready, in a room, idle so that the room job gives no XP.</summary>
    private static async Task<FakePlayer> ReadyPlayerAsync(FakeHotel hotel, string name, int diamonds = 0)
    {
        var player = await hotel.LoginAsync(name);
        player.Wallet[Currency.Diamonds] = diamonds;
        await hotel.EnterRoomAsync(player, Lobby);
        await hotel.ClientReadyAsync(player);
        player.IsIdle = true;

        return player;
    }

    private static async Task ChatAsync(FakeHotel hotel, FakePlayer player, int lines)
    {
        for (var line = 0; line < lines; line++) {
            await hotel.SayAsync(player, $"line {line}");
        }
    }

    private static StateMessage LastState(FakePlayer player) => player.Messages.OfType<StateMessage>().Last();

    private static void AssertState(StateMessage state, int seasonId, long xp, int level, bool goldPass, int[] freeClaimed)
    {
        Assert.Equal((seasonId, xp, level, goldPass), (state.SeasonId, state.Xp, state.Level, state.GoldPass));
        Assert.Equal(freeClaimed, state.FreeClaimed);
        Assert.Empty(state.GoldClaimed);
    }

    /// <summary>The plugin's own progress and chat handler, on a storage that counts the table calls.</summary>
    private static (BattlePassProgress Progress, XpFromEvents Chat, CountingStorage Storage) CountedParts(FakeHotel hotel)
    {
        var services = hotel.Services;
        var storage = new CountingStorage(services.GetRequiredService<IStorage>());
        var progress = new BattlePassProgress(services.GetRequiredService<SeasonCatalog>(), storage, services.GetRequiredService<IClientMessages>(),
            services.GetRequiredService<ITexts<BattlePassTexts>>(), services.GetRequiredService<ISettings<BattlePassSettings>>());

        return (progress, new XpFromEvents(progress, services.GetRequiredService<ISettings<BattlePassSettings>>()), storage);
    }

    private static ValueTask ChatLineAsync(XpFromEvents chat, FakePlayer player) => chat.HandleAsync(new PlayerChatted(player, Lobby.Id, "hello", ChatKind.Talk), new Event());

    [Fact]
    public async Task AChatLineOfAPlayerWithTheClientPartMakesNoTableReadAndOneWrite()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        var (progress, chat, storage) = CountedParts(hotel);

        // What the plugin does when the client part is ready.
        await progress.SendAllAsync(frank);
        storage.Reset();
        await ChatLineAsync(chat, frank);
        var first = (storage.Reads, storage.Writes);
        storage.Reset();
        await ChatLineAsync(chat, frank);

        Assert.True(first == (0, 1), $"The first chat line made {first.Reads} table reads and {first.Writes} writes.");
        Assert.True((storage.Reads, storage.Writes) == (0, 1), $"The second chat line made {storage.Reads} table reads and {storage.Writes} writes.");
        AssertState(LastState(frank), 1, 4, 1, false, []);
        Assert.Equal(4L, (await hotel.Storage.Table<SeasonXp>().GetAsync(frank.Id, 1))?.Xp);
    }

    [Fact]
    public async Task AGainOfAPlayerWithoutTheClientPartMakesNoTableReadAndOneWriteAfterTheFirst()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await hotel.LoginAsync("Frank");
        await hotel.EnterRoomAsync(frank, Lobby);
        var (_, chat, storage) = CountedParts(hotel);

        await ChatLineAsync(chat, frank);
        storage.Reset();
        await ChatLineAsync(chat, frank);

        Assert.True((storage.Reads, storage.Writes) == (0, 1), $"The second gain made {storage.Reads} table reads and {storage.Writes} writes.");
        Assert.Equal("You reached tier 1 of the battle pass.", Assert.Single(frank.Bubbles).Text);
        Assert.Equal(4L, (await hotel.Storage.Table<SeasonXp>().GetAsync(frank.Id, 1))?.Xp);
    }

    [Fact]
    public async Task TheStateAfterAGainIsRightAfterAClaim()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        await ChatAsync(hotel, frank, 2);

        await hotel.RequestFromClientAsync<ClaimResult>(frank, new ClaimRequest(1, PassTrack.Free));
        await ChatAsync(hotel, frank, 1);

        AssertState(LastState(frank), 1, 6, 1, false, [1]);
    }

    [Fact]
    public async Task TheStateAfterAGainIsRightAfterStaffGiveTheGoldPassToAPlayerWhoIsOnline()
    {
        await using var hotel = await WithSeasonAsync();
        var staff = (await hotel.LoginAsync("Staff")).Grant("battlepass.staff");
        await hotel.EnterRoomAsync(staff, Lobby);
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        await ChatAsync(hotel, frank, 1);

        await hotel.SayAsync(staff, ":givegoldpass Frank");
        var afterGift = LastState(frank);
        await ChatAsync(hotel, frank, 1);

        Assert.True(afterGift.GoldPass);
        AssertState(LastState(frank), 1, 4, 1, true, []);
    }

    [Fact]
    public async Task TheStateAfterAGainIsRightAfterABoughtGoldPassAndLevel()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank", diamonds: 40);
        await ChatAsync(hotel, frank, 1);

        await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyGoldPassRequest(GoldPassPrice));
        await hotel.RequestFromClientAsync<PurchaseResult>(frank, new BuyLevelRequest(1, LevelPrice));
        await ChatAsync(hotel, frank, 1);

        AssertState(LastState(frank), 1, 6, 1, true, []);
        Assert.Equal(10, frank.Wallet[Currency.Diamonds]);
    }

    [Fact]
    public async Task TheStateAfterAGainIsRightAfterANewLogin()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        await ChatAsync(hotel, frank, 2);
        await hotel.LogoutAsync(frank);

        // While Frank is offline, the gold pass and a claim are stored, as a website or an older session could do.
        await hotel.Storage.Table<GoldPass>().UpsertAsync(new GoldPass { PlayerId = frank.Id, SeasonId = 1, Source = PassSource.Website, GivenAt = DateTime.UtcNow });
        await hotel.Storage.Table<Claim>().UpsertAsync(new Claim { PlayerId = frank.Id, SeasonId = 1, Level = 1, ClaimedAt = DateTime.UtcNow });
        await hotel.LoginAsync(frank);
        await hotel.EnterRoomAsync(frank, Lobby);
        await hotel.ClientReadyAsync(frank);
        frank.IsIdle = true;
        await ChatAsync(hotel, frank, 1);

        AssertState(LastState(frank), 1, 6, 1, true, [1]);
    }

    [Fact]
    public async Task TheStateAfterAGainIsRightAfterAPluginRestart()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        await ChatAsync(hotel, frank, 3);
        await hotel.Storage.Table<Claim>().UpsertAsync(new Claim { PlayerId = frank.Id, SeasonId = 1, Level = 1, ClaimedAt = DateTime.UtcNow });

        // A restarted plugin has new objects and the same tables.
        var (progress, chat, _) = CountedParts(hotel);
        await progress.SendAllAsync(frank);
        await ChatLineAsync(chat, frank);

        AssertState(LastState(frank), 1, 8, 1, false, [1]);
    }

    [Fact]
    public async Task TheStateAfterAGainIsRightAfterTheSeasonOrItsTiersChangeWhileThePlayerIsOnline()
    {
        await using var hotel = await WithSeasonAsync();
        var frank = await ReadyPlayerAsync(hotel, "Frank");
        await ChatAsync(hotel, frank, 2);
        await hotel.RequestFromClientAsync<ClaimResult>(frank, new ClaimRequest(1, PassTrack.Free));
        await hotel.Storage.Table<Season>().UpsertAsync(new Season { Id = 2, Name = "Weekend", StartsAt = DateTime.UtcNow.AddMinutes(-1), EndsAt = DateTime.UtcNow.AddDays(2) });
        await hotel.Storage.Table<Tier>().UpsertAsync(new Tier { SeasonId = 2, Level = 1, XpNeeded = 2 });

        await hotel.AdvanceAsync(TimeSpan.FromMinutes(1));
        await ChatAsync(hotel, frank, 1);
        var inNewSeason = LastState(frank);
        await hotel.Storage.Table<Tier>().UpsertAsync(new Tier { SeasonId = 2, Level = 1, XpNeeded = 1 });
        await hotel.Storage.Table<Claim>().UpsertAsync(new Claim { PlayerId = frank.Id, SeasonId = 2, Level = 1, ClaimedAt = DateTime.UtcNow });
        await hotel.Storage.Table<Tier>().UpsertAsync(new Tier { SeasonId = 2, Level = 2, XpNeeded = 4 });
        await hotel.AdvanceAsync(TimeSpan.FromMinutes(1));
        await ChatAsync(hotel, frank, 1);

        AssertState(inNewSeason, 2, 2, 1, false, []);
        AssertState(LastState(frank), 2, 4, 2, false, [1]);
    }

    private sealed class Event : EventContext
    {
        public override CancellationToken Cancellation => CancellationToken.None;
    }

    /// <summary>The storage of the fake hotel. It counts the table reads and writes.</summary>
    private sealed class CountingStorage(IStorage inner) : IStorage
    {
        public int Reads { get; private set; }
        public int Writes { get; private set; }

        public void Reset() => (Reads, Writes) = (0, 0);

        public ITable<TRow> Table<TRow>() where TRow : class, new() => new CountingTable<TRow>(inner.Table<TRow>(), this);

        public ValueTask TransactionAsync(Func<IStorage, ValueTask> work)
        {
            Writes++;

            return inner.TransactionAsync(work);
        }

        private sealed class CountingTable<TRow>(ITable<TRow> rows, CountingStorage owner) : ITable<TRow> where TRow : class, new()
        {
            public ValueTask<TRow?> GetAsync(params object[] key) => Read(rows.GetAsync(key));
            public ValueTask<IReadOnlyList<TRow>> GetManyAsync(IEnumerable<object> keys) => Read(rows.GetManyAsync(keys));

            public ValueTask<IReadOnlyList<TRow>> RangeAsync<TValue>(Expression<Func<TRow, TValue>> column, TValue from, TValue to, int limit, bool descending = false) =>
                Read(rows.RangeAsync(column, from, to, limit, descending));

            public ValueTask<IReadOnlyList<TRow>> WhereAsync<TValue>(Expression<Func<TRow, TValue>> column, TValue value, int limit) => Read(rows.WhereAsync(column, value, limit));
            public ValueTask<IReadOnlyList<TRow>> TopAsync<TValue>(Expression<Func<TRow, TValue>> column, int count) => Read(rows.TopAsync(column, count));
            public ValueTask<long> CountAsync() => Read(rows.CountAsync());
            public ValueTask UpsertAsync(TRow row) => Write(rows.UpsertAsync(row));
            public ValueTask<long> AddAsync(Expression<Func<TRow, long>> column, long amount, params object[] key) => Write(rows.AddAsync(column, amount, key));
            public ValueTask<bool> DeleteAsync(params object[] key) => Write(rows.DeleteAsync(key));

            private ValueTask<T> Read<T>(ValueTask<T> call)
            {
                owner.Reads++;

                return call;
            }

            private ValueTask<T> Write<T>(ValueTask<T> call)
            {
                owner.Writes++;

                return call;
            }

            private ValueTask Write(ValueTask call)
            {
                owner.Writes++;

                return call;
            }
        }
    }
}
