namespace Plus.Plugin.Testing;

/// <summary>The players of the fake hotel and the calls that give, take or change something. The checks are those of the emulator.</summary>
internal sealed class FakePlayers(FakeHotel hotel) : IPlayers, IPlayerActions
{
    private const int MostProfilesPerCall = 500;
    private const int MostFurniPerGift = 100;
    private const int MostFurniPerDelete = 500;
    private const int LongestLook = 255;
    private const int LongestMotto = 38;
    private const int LongestReason = 255;
    private const int LongestBadgeCode = 35;
    private const int HighestEffect = 99_999;
    private const long LongestEffectOrMute = 365L * 24 * 60 * 60;
    private const long LongestBan = 100L * 365 * 24 * 60 * 60;

    public IReadOnlyCollection<IPlayer> Online => hotel.Known.Where(player => player.IsOnline).ToList();

    public IPlayerActions Actions => this;

    public IPlayer? Find(PlayerId playerId) => hotel.Known.FirstOrDefault(player => player.Id == playerId && player.IsOnline);

    public IPlayer? Find(string name) => hotel.Known.FirstOrDefault(player => player.IsOnline && string.Equals(player.Name, name, StringComparison.OrdinalIgnoreCase));

    public async ValueTask<PlayerProfile?> ProfileAsync(PlayerId playerId)
    {
        await hotel.CallAsync(null, false);

        return hotel.Known.FirstOrDefault(player => player.Id == playerId) is { } found ? Profile(found) : null;
    }

    public async ValueTask<PlayerProfile?> ProfileAsync(string name)
    {
        await hotel.CallAsync(null, false);

        return hotel.Known.FirstOrDefault(player => string.Equals(player.Name, name, StringComparison.OrdinalIgnoreCase)) is { } found ? Profile(found) : null;
    }

    public async ValueTask<IReadOnlyDictionary<PlayerId, PlayerProfile>> ProfilesAsync(IReadOnlyCollection<PlayerId> players)
    {
        await hotel.CallAsync(null, false);
        var ids = players.Distinct().ToList();

        if (ids.Count > MostProfilesPerCall) {
            throw Invalid($"One call reads at most {MostProfilesPerCall} profiles.");
        }

        return hotel.Known.Where(player => ids.Contains(player.Id)).ToDictionary(player => player.Id, Profile);
    }

    public async ValueTask<int> CountFurniAsync(PlayerId player, int definitionId)
    {
        await hotel.CallAsync(null, false);

        if (definitionId <= 0) {
            throw Invalid("The definition id must be above zero.");
        }

        return Known(player).Furni.GetValueOrDefault(definitionId);
    }

    public ValueTask<GrantResult> GiveCurrencyAsync(PlayerId playerId, Currency currency, int amount, OnceKey once) => CurrencyAsync(playerId, currency, amount, once, give: true);

    public ValueTask<GrantResult> TakeCurrencyAsync(PlayerId playerId, Currency currency, int amount, OnceKey once) => CurrencyAsync(playerId, currency, amount, once, give: false);

    private async ValueTask<GrantResult> CurrencyAsync(PlayerId playerId, Currency currency, int amount, OnceKey once, bool give)
    {
        await hotel.CallAsync(null, false);

        if (amount <= 0) {
            throw Invalid("The amount must be above zero.");
        }

        return hotel.Once(once, () =>
        {
            var player = Known(playerId);

            // -1 is credits. Every other currency is an activity point type from 0 up.
            if (currency.Type < -1) {
                throw Invalid($"This hotel has no currency with the number {currency.Type}.");
            }

            var balance = player.Wallet.GetValueOrDefault(currency);

            if (!give && balance < amount) {
                throw Invalid("The player does not have enough of this currency.");
            }

            player.Wallet[currency] = give ? balance + amount : balance - amount;
        });
    }

    public async ValueTask<GrantResult> GiveFurniAsync(PlayerId playerId, int furniDefinitionId, int amount, OnceKey once)
    {
        await hotel.CallAsync(null, false);

        if (furniDefinitionId <= 0 || amount is < 1 or > MostFurniPerGift) {
            throw Invalid($"The furni needs a definition id above zero and an amount from 1 to {MostFurniPerGift}.");
        }

        return hotel.Once(once, () =>
        {
            var player = Known(playerId);
            player.Furni[furniDefinitionId] = player.Furni.GetValueOrDefault(furniDefinitionId) + amount;
        });
    }

    public async ValueTask<bool> DeleteFurniAsync(PlayerId playerId, IReadOnlyCollection<FurniId> furni)
    {
        await hotel.CallAsync(null, false);

        if (furni.Count is 0 or > MostFurniPerDelete || furni.Any(id => id.Value <= 0) || furni.Distinct().Count() != furni.Count) {
            throw Invalid($"A delete names 1 to {MostFurniPerDelete} different furni ids above zero.");
        }

        var player = OnlinePlayer(playerId);

        if (player.IsTrading || !furni.All(player.InventoryFurni.ContainsKey)) {
            return false;
        }

        player.RemoveInventoryFurni(furni);

        return true;
    }

    public async ValueTask<GrantResult> GiveBadgeAsync(PlayerId playerId, string badge, OnceKey once)
    {
        await hotel.CallAsync(null, false);
        CheckBadge(badge);

        return hotel.Once(once, () => Known(playerId).Badges.Add(badge));
    }

    /// <summary>Takes the badge from a player who is online or offline.</summary>
    public async ValueTask<GrantResult> TakeBadgeAsync(PlayerId playerId, string badge, OnceKey once)
    {
        await hotel.CallAsync(null, false);
        CheckBadge(badge);

        return hotel.Once(once, () => Known(playerId).Badges.Remove(badge));
    }

    public async ValueTask<bool> SetLookAsync(PlayerId playerId, string look, string gender)
    {
        await hotel.CallAsync(null, false);
        look ??= "";
        gender = (gender ?? "").ToUpperInvariant();

        if (look.Length is 0 or > LongestLook || gender is not ("M" or "F")) {
            throw Invalid($"A look has 1 to {LongestLook} characters and the gender is M or F.");
        }

        var player = OnlinePlayer(playerId);
        player.Look = look;
        player.Gender = gender;

        return true;
    }

    public async ValueTask SetMottoAsync(PlayerId playerId, string motto)
    {
        await hotel.CallAsync(null, false);

        if ((motto ?? "").Length > LongestMotto) {
            throw Invalid($"A motto has at most {LongestMotto} characters.");
        }

        OnlinePlayer(playerId).Motto = motto ?? "";
    }

    public async ValueTask GiveEffectAsync(PlayerId playerId, int effectId, TimeSpan duration)
    {
        await hotel.CallAsync(null, false);

        if (effectId is < 1 or > HighestEffect || Seconds(duration) is < 1 or > LongestEffectOrMute) {
            throw Invalid($"An effect has an id from 1 to {HighestEffect} and lasts from 1 second to 365 days.");
        }

        OnlinePlayer(playerId).Effects.Add(new(effectId, duration));
    }

    public async ValueTask ShowEffectAsync(PlayerId playerId, int effectId)
    {
        await hotel.CallAsync(null, false);

        if (effectId is < 0 or > HighestEffect) {
            throw Invalid($"A shown effect has an id from 0 to {HighestEffect}. 0 takes it off.");
        }

        var player = OnlinePlayer(playerId);

        if (player.RoomId is not { } roomId) {
            throw Invalid("The player is not in a room.");
        }

        player.ShownEffect = effectId;

        if (hotel.Rooms.All.FirstOrDefault(room => room.Info.Id == roomId) is { } room) {
            for (var index = 0; index < room.Avatars.Count; index++) {
                if (room.Avatars[index].PlayerId == playerId) {
                    room.Avatars[index] = room.Avatars[index] with { Effect = effectId };
                }
            }
        }
    }

    public async ValueTask KickAsync(PlayerId playerId, string reason = "")
    {
        await hotel.CallAsync(null, false);

        reason ??= "";

        if (reason.Length > LongestReason) {
            throw Invalid($"A reason has at most {LongestReason} characters.");
        }

        var player = OnlinePlayer(playerId);

        if (player.RoomId == null) {
            throw Invalid("The player is not in a room.");
        }

        player.Sanctions.Add(new("kick", TimeSpan.Zero, reason));

        if (reason.Length > 0) {
            player.Alerts.Add(reason);
        }

        await hotel.TakeOutOfRoomAsync(player);
    }

    public async ValueTask MuteAsync(PlayerId playerId, TimeSpan duration)
    {
        await hotel.CallAsync(null, false);

        if (Seconds(duration) is < 1 or > LongestEffectOrMute) {
            throw Invalid("A mute lasts from 1 second to 365 days.");
        }

        Known(playerId).Sanctions.Add(new("mute", duration, ""));
    }

    public async ValueTask BanAsync(PlayerId playerId, TimeSpan duration, string reason)
    {
        await hotel.CallAsync(null, false);

        if (Seconds(duration) is < 1 or > LongestBan || (reason ?? "").Length > LongestReason) {
            throw Invalid($"A ban lasts from 1 second to 100 years, and its reason has at most {LongestReason} characters.");
        }

        Known(playerId).Sanctions.Add(new("ban", duration, reason ?? ""));
    }

    private static void CheckBadge(string? badge)
    {
        if ((badge ?? "").Length is 0 or > LongestBadgeCode) {
            throw Invalid($"A badge code has 1 to {LongestBadgeCode} characters.");
        }
    }

    private static PlayerProfile Profile(FakePlayer player) => new(player.Id, player.Name, player.Look, player.Gender, player.Motto, player.IsOnline);

    private FakePlayer Known(PlayerId playerId) =>
        hotel.Known.FirstOrDefault(player => player.Id == playerId) ?? throw new PluginCallException(CallError.NotFound, $"The player {playerId} does not exist.");

    private FakePlayer OnlinePlayer(PlayerId playerId) =>
        Known(playerId) is { IsOnline: true } player ? player : throw new PluginCallException(CallError.NotFound, $"The player {playerId} is not online.");

    /// <summary>Whole seconds, rounded up, as the plugin process sends them.</summary>
    private static long Seconds(TimeSpan duration) => (long)Math.Ceiling(duration.TotalSeconds);

    private static PluginCallException Invalid(string message) => new(CallError.Invalid, message);
}
