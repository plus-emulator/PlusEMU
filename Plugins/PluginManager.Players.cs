using Plus.Plugin.Protocol;
using Plus.Plugins.Storage;

namespace Plus.Plugins;

internal sealed partial class PluginManager
{
    private const int MostProfilesPerCall = 500;

    private static readonly byte[] Done = [1];
    private static readonly byte[] AlreadyDone = [0];

    /// <summary>Runs a call of a plugin that gives, takes or reads something of a player.</summary>
    private async Task<(CallOutcome Outcome, byte[] Answer)> PlayerCallAsync(Entry member, Call call)
    {
        switch (call.Kind) {
            case CallKind.PlayerCurrency:
                var currency = WireCodec.Decode<CurrencyChange>(call.Body);

                if (currency.Amount == 0) {
                    return (new(CallStatus.Invalid, "The amount must not be zero."), []);
                }

                return await OnceAsync(member, currency.OnceKey, currency.KeepForever,
                    () => _environment.ChangeCurrencyAsync(currency.PlayerId, currency.Type, currency.Amount),
                    currency.Amount > 0
                        ? $"gave {currency.Amount} of currency {currency.Type} to player {currency.PlayerId}"
                        : $"took {-(long)currency.Amount} of currency {currency.Type} from player {currency.PlayerId}");
            case CallKind.PlayerBadge:
                var badge = WireCodec.Decode<BadgeChange>(call.Body);

                return await OnceAsync(member, badge.OnceKey, badge.KeepForever,
                    () => _environment.ChangeBadgeAsync(badge.PlayerId, badge.Badge, badge.Take),
                    badge.Take ? $"took the badge {badge.Badge} from player {badge.PlayerId}" : $"gave the badge {badge.Badge} to player {badge.PlayerId}");
            default:
                var query = WireCodec.Decode<ProfileQuery>(call.Body);

                if (query.Ids.Length > MostProfilesPerCall) {
                    return (new(CallStatus.Invalid, $"One call reads at most {MostProfilesPerCall} profiles."), []);
                }

                var profiles = await _environment.ProfilesAsync(query.Ids, query.Name);

                return (CallStatus.Ok, WireCodec.Encode(new ProfileList(profiles.ToArray())));
        }
    }

    /// <summary>
    /// Runs when a plugin has said which permission keys it reads. The plugin's own keys become known to the hotel,
    /// and the plugin gets the rights of the players who are online, before it starts.
    /// </summary>
    private void KeysDeclared(Group group, Entry member)
    {
        string[] keys;
        string[] numbers;
        (string Key, string Description)[] own;

        lock (member.EventGate) {
            keys = member.KeysThisRun.Keys.Order(StringComparer.Ordinal).ToArray();
            numbers = member.KeysThisRun.Where(key => key.Value.HasNumber).Select(key => key.Key).ToArray();
            own = member.KeysThisRun.Where(key => key.Key.StartsWith(member.Manifest.Id + ".", StringComparison.Ordinal)).Select(key => (key.Key, key.Value.Description)).ToArray();
            member.Keys = keys;
            member.NumberKeys = numbers;
        }

        if (keys.Length == 0) {
            return;
        }

        // The plugin hears of every login, so the rights of a player go to it before anything else about that player.
        lock (_lock) {
            member.EventsThisRun.Add(PluginEventType.PlayerLoggedIn);
        }

        // A key of the hotel that the plugin only reads is known already.
        _environment.RegisterKeys(member.Manifest.Id, own);
        PlayerSnapshot[] online = [];
        _environment.WithOnlinePlayers(players => online = players.ToArray());

        if (online.Length > 0) {
            group.Connection.Send(new PlayerRights(member.Index, online.Select(player => _environment.RightsOf(player.Id, keys, numbers)).ToArray()));
        }
    }

    /// <summary>The rights of a player who is online changed. Every plugin that reads keys gets the new rights.</summary>
    public void RightsChanged(int playerId)
    {
        foreach (var group in Groups()) {
            foreach (var member in group.Members.Where(member => member.Group == group && member.Keys.Length > 0)) {
                group.Connection?.Send(new PlayerRights(member.Index, [_environment.RightsOf(playerId, member.Keys, member.NumberKeys)]));
            }
        }
    }

    /// <summary>
    /// Does something for a plugin at most once per key. The key is taken first. When the hotel then refuses or fails,
    /// the key is given back, so the plugin can try again. A crash between the two leaves the key taken: nothing is ever given twice.
    /// </summary>
    private async Task<(CallOutcome Outcome, byte[] Answer)> OnceAsync(Entry member, string key, bool keepForever, Func<Task<CallOutcome>> action, string whatForTheOwner)
    {
        if (key.Length == 0) {
            return (new(CallStatus.Invalid, "A call that gives or takes needs a once-only key, for example \"reward:42:level10\"."), []);
        }

        if (_environment.Storage is not { } storage) {
            throw new PluginStorageException("This hotel has no storage for plugins, so it cannot remember once-only keys.");
        }

        var plugin = member.Manifest.Id;

        if (!await storage.TryClaimAsync(plugin, key, keepForever)) {
            return (CallStatus.AlreadyDone, AlreadyDone);
        }

        CallOutcome outcome;

        try {
            outcome = await action();
        }
        catch {
            await storage.ReleaseAsync(plugin, key);

            throw;
        }

        if (outcome.Status != CallStatus.Ok) {
            await storage.ReleaseAsync(plugin, key);

            return (outcome, []);
        }

        _environment.Audit(plugin, $"{whatForTheOwner} (key {key})");

        return (outcome, Done);
    }
}
