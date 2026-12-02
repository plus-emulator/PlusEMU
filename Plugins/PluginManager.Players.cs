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
