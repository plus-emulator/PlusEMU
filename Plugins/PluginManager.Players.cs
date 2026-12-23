using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Plus.Plugin.Protocol;
using Plus.Plugins.Storage;

namespace Plus.Plugins;

internal sealed partial class PluginManager
{
    private const int MostProfilesPerCall = 500;
    private const int MostFurniPerGift = 100;
    private const int MostFurniPerDelete = 500;
    private const int LongestLook = 255;
    private const int LongestMotto = 38;
    private const int LongestReason = 255;
    private const int LongestBubble = 512;
    private const int HighestEffect = 99_999;
    private const long LongestEffectOrMute = 365L * 24 * 60 * 60;
    private const long LongestBan = 100L * 365 * 24 * 60 * 60;
    private const int MostFriendCategories = 100;
    private const int LongestCategoryName = 50;

    private readonly ConcurrentDictionary<(string Plugin, string Key), TaskCompletionSource> _onceCalls = new();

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
            case CallKind.PlayerFurni:
                var furni = WireCodec.Decode<FurniGift>(call.Body);

                if (furni.DefinitionId <= 0 || furni.Amount is < 1 or > MostFurniPerGift) {
                    return (new(CallStatus.Invalid, $"The furni needs a definition id above zero and an amount from 1 to {MostFurniPerGift}."), []);
                }

                return await OnceAsync(member, furni.OnceKey, furni.KeepForever,
                    () => _environment.GiveFurniAsync(furni.PlayerId, furni.DefinitionId, furni.Amount),
                    $"gave {furni.Amount} of furni {furni.DefinitionId} to player {furni.PlayerId}");
            case CallKind.PlayerLook:
                var look = WireCodec.Decode<LookChange>(call.Body);
                var gender = look.Gender.ToUpperInvariant();

                if (look.Look.Length is 0 or > LongestLook || gender is not ("M" or "F")) {
                    return (new(CallStatus.Invalid, $"A look has 1 to {LongestLook} characters and the gender is M or F."), []);
                }

                var changed = await _environment.SetLookAsync(look.PlayerId, look.Look, gender);

                // A look that the hotel refuses is an answer, not an error.
                return changed.Status == CallStatus.Invalid ? (CallStatus.Ok, AlreadyDone) : (changed, changed.Status == CallStatus.Ok ? Done : []);
            case CallKind.PlayerMotto:
                var motto = WireCodec.Decode<PlayerText>(call.Body);

                return motto.Text.Length > LongestMotto
                    ? (new(CallStatus.Invalid, $"A motto has at most {LongestMotto} characters."), [])
                    : (await _environment.SetMottoAsync(motto.PlayerId, motto.Text), []);
            case CallKind.PlayerEffect:
                var effect = WireCodec.Decode<EffectGift>(call.Body);

                if (effect.EffectId is < 1 or > HighestEffect || effect.Seconds is < 1 or > LongestEffectOrMute) {
                    return (new(CallStatus.Invalid, $"An effect has an id from 1 to {HighestEffect} and lasts from 1 second to 365 days."), []);
                }

                return (await _environment.GiveEffectAsync(effect.PlayerId, effect.EffectId, (int)effect.Seconds), []);
            case CallKind.PlayerShowEffect:
                var shown = WireCodec.Decode<EffectShow>(call.Body);

                return shown.EffectId is < 0 or > HighestEffect
                    ? (new(CallStatus.Invalid, $"A shown effect has an id from 0 to {HighestEffect}. 0 takes it off."), [])
                    : (await _environment.ShowEffectAsync(shown.PlayerId, shown.EffectId), []);
            case CallKind.PlayerKick:
                var kick = WireCodec.Decode<PlayerText>(call.Body);

                if (kick.Text.Length > LongestReason) {
                    return (new(CallStatus.Invalid, $"A reason has at most {LongestReason} characters."), []);
                }

                return Audited(member, await _environment.KickAsync(kick.PlayerId, kick.Text),
                    $"kicked player {kick.PlayerId} out of the room{(kick.Text.Length > 0 ? ": " + kick.Text : "")}");
            case CallKind.PlayerMute:
                var mute = WireCodec.Decode<Sanction>(call.Body);

                if (mute.Seconds is < 1 or > LongestEffectOrMute) {
                    return (new(CallStatus.Invalid, "A mute lasts from 1 second to 365 days."), []);
                }

                return Audited(member, await _environment.MuteAsync(mute.PlayerId, (int)mute.Seconds), $"muted player {mute.PlayerId} for {mute.Seconds} seconds");
            case CallKind.PlayerBan:
                var ban = WireCodec.Decode<Sanction>(call.Body);

                if (ban.Seconds is < 1 or > LongestBan || ban.Reason.Length > LongestReason) {
                    return (new(CallStatus.Invalid, $"A ban lasts from 1 second to 100 years, and its reason has at most {LongestReason} characters."), []);
                }

                return Audited(member, await _environment.BanAsync(member.Manifest.Id, ban.PlayerId, ban.Seconds, ban.Reason),
                    $"banned player {ban.PlayerId} for {ban.Seconds} seconds{(ban.Reason.Length > 0 ? ": " + ban.Reason : "")}");
            case CallKind.PlayerBubble:
                var bubble = WireCodec.Decode<BubbleText>(call.Body);

                if (bubble.Text.Length is 0 or > LongestBubble || bubble.Image.Length > LongestBubble || bubble.Image.Length > 0 && !IsWebAddress(bubble.Image)) {
                    return (new(CallStatus.Invalid, $"A bubble has 1 to {LongestBubble} characters of text, and its image is empty or an http or https address."), []);
                }

                return (_environment.Bubble(bubble.PlayerId, bubble.Text, bubble.Image), []);
            case CallKind.PlayerFurniCount:
                var count = WireCodec.Decode<FurniCountQuery>(call.Body);

                if (count.DefinitionId <= 0) {
                    return (new(CallStatus.Invalid, "The definition id must be above zero."), []);
                }

                var (counted, number) = await _environment.CountFurniAsync(count.PlayerId, count.DefinitionId);

                return (counted, counted.Status == CallStatus.Ok ? WireCodec.Encode(new FurniCount(number)) : []);
            case CallKind.PlayerFurniDelete:
                var delete = WireCodec.Decode<FurniDelete>(call.Body);

                if (delete.FurniIds.Length is 0 or > MostFurniPerDelete || delete.FurniIds.Any(id => id <= 0) || delete.FurniIds.Distinct().Count() != delete.FurniIds.Length) {
                    return (new(CallStatus.Invalid, $"A delete names 1 to {MostFurniPerDelete} different furni ids above zero."), []);
                }

                var (removed, gone) = await _environment.DeleteFurniAsync(delete.PlayerId, delete.FurniIds.Select(id => (uint)id).ToArray());

                if (removed.Status != CallStatus.Ok) {
                    return (removed, []);
                }

                if (gone) {
                    Audit(member.Manifest.Id, $"deleted {delete.FurniIds.Length} furni ({string.Join(", ", delete.FurniIds)}) from the inventory of player {delete.PlayerId}");
                }

                return (CallStatus.Ok, gone ? Done : AlreadyDone);
            case CallKind.PlayerCommands:
                var commands = _environment.CommandsOf(WireCodec.Decode<CommandsQuery>(call.Body).PlayerId);

                return (CallStatus.Ok, WireCodec.Encode(new CommandList(commands.ToArray())));
            case CallKind.PlayerIsFriend:
                var friend = WireCodec.Decode<FriendQuery>(call.Body);

                return (CallStatus.Ok, WireCodec.Encode(new FriendAnswer(_environment.IsFriend(friend.PlayerId, friend.OtherId))));
            case CallKind.PlayerFriendCategories:
                var list = WireCodec.Decode<FriendCategoryList>(call.Body);

                return FriendCategoryRule(list) is { } broken
                    ? (new(CallStatus.Invalid, broken), [])
                    : (_environment.ShowFriendCategories(list.PlayerId, list.Categories, list.Friends), []);
            default:
                var query = WireCodec.Decode<ProfileQuery>(call.Body);

                if (query.Ids.Length > MostProfilesPerCall) {
                    return (new(CallStatus.Invalid, $"One call reads at most {MostProfilesPerCall} profiles."), []);
                }

                var profiles = await _environment.ProfilesAsync(query.Ids, query.Name);

                return (CallStatus.Ok, WireCodec.Encode(new ProfileList(profiles.ToArray())));
        }
    }

    /// <summary>The rule that the friend categories break, or null.</summary>
    private static string? FriendCategoryRule(FriendCategoryList list)
    {
        if (list.Categories.Length > MostFriendCategories) {
            return $"A friend list shows at most {MostFriendCategories} categories.";
        }

        if (list.Categories.Any(category => category.Id < 1 || category.Name.Trim().Length == 0 || category.Name.Length > LongestCategoryName || category.Name.Any(char.IsControl))) {
            return $"A category has an id from 1 up and a name of 1 to {LongestCategoryName} characters without control characters.";
        }

        var ids = list.Categories.Select(category => category.Id).ToHashSet();

        if (ids.Count != list.Categories.Length) {
            return "Two categories have the same id.";
        }

        return list.Friends.Any(friend => friend.CategoryId != 0 && !ids.Contains(friend.CategoryId))
            ? "A friend is in a category that is not in the list."
            : null;
    }

    /// <summary>Writes down a kick, mute or ban that the hotel did, with the plugin that asked for it.</summary>
    private (CallOutcome Outcome, byte[] Answer) Audited(Entry member, CallOutcome outcome, string whatForTheOwner)
    {
        if (outcome.Status == CallStatus.Ok) {
            Audit(member.Manifest.Id, whatForTheOwner);
        }

        return (outcome, []);
    }

    /// <summary>Text from a plugin is part of the line, so a control character becomes a space and cannot start a line of its own.</summary>
    private void Audit(string pluginId, string text) => _environment.Audit(pluginId, string.Concat(text.Select(character => char.IsControl(character) ? ' ' : character)));

    private static bool IsWebAddress(string text) => Uri.TryCreate(text, UriKind.Absolute, out var address) && address.Scheme is "http" or "https";

    /// <summary>
    /// Runs when a plugin has said which permission keys it reads. The plugin's own keys become known to the hotel,
    /// and the plugin gets the rights of the players who are online, before it starts.
    /// </summary>
    private void KeysDeclared(Group group, Entry member)
    {
        string[] keys;
        string[] numbers;
        (string Key, string Description)[] own;
        bool named;

        lock (member.EventGate) {
            keys = member.KeysThisRun.Keys.Order(StringComparer.Ordinal).ToArray();
            numbers = member.KeysThisRun.Where(key => key.Value.HasNumber).Select(key => key.Key).ToArray();
            own = member.KeysThisRun.Where(key => key.Key.StartsWith(member.Manifest.Id + ".", StringComparison.Ordinal)).Select(key => (key.Key, key.Value.Description)).ToArray();
            member.Keys = keys;
            member.NumberKeys = numbers;
            named = member.NamedKeys;
        }

        // The plugin hears of every login, so the rights of a player go to it before anything else about that player.
        // The plugin process expects this as soon as the plugin names a key, also when the key was refused.
        if (named) {
            lock (_lock) {
                member.EventsThisRun.Add(PluginEventType.PlayerLoggedIn);
            }
        }

        if (keys.Length == 0) {
            return;
        }

        try {
            // A key of the hotel that the plugin only reads is known already.
            _environment.RegisterKeys(member.Manifest.Id, own);
        }
        catch (Exception e) {
            // The plugin still loads. Until the keys are stored, no role can hold them, so no player has them.
            _logger.LogError(e, "The permission keys of the plugin {Plugin} could not be made known to the hotel", member.Manifest.Id);
        }

        _environment.WithOnlinePlayers(players =>
        {
            lock (member.EventGate) {
                SendRights(group.Connection, member, players);
            }
        });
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
        var mine = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // A second call with the same key waits for the first. It must not answer "already done" for something that may still fail.
        while (_onceCalls.GetOrAdd((plugin, key), mine) is { } running && running != mine) {
            await running.Task;
        }

        try {
            if (!await storage.TryClaimAsync(plugin, key, keepForever)) {
                return (CallStatus.AlreadyDone, AlreadyDone);
            }

            CallOutcome outcome;

            try {
                outcome = await action();
            }
            catch {
                await ReleaseAsync(storage, plugin, key);

                throw;
            }

            if (outcome.Status != CallStatus.Ok) {
                await ReleaseAsync(storage, plugin, key);

                return (outcome, []);
            }

            Audit(plugin, $"{whatForTheOwner} (key {key})");

            return (outcome, Done);
        }
        finally {
            _onceCalls.TryRemove(new KeyValuePair<(string, string), TaskCompletionSource>((plugin, key), mine));
            mine.SetResult();
        }
    }

    /// <summary>Gives a once-only key back. When that fails the key stays taken, and the log says so, because nothing was given for it.</summary>
    private async Task ReleaseAsync(IPluginStorage storage, string plugin, string key)
    {
        try {
            await storage.ReleaseAsync(plugin, key);
        }
        catch (Exception e) {
            _logger.LogError(e, "The once-only key {Key} of the plugin {Plugin} could not be given back. It stays taken, but nothing was given for it", key, plugin);
        }
    }
}
