using System.Text.Json;
using Microsoft.Extensions.Logging;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Games.Teams;
using Plus.HabboHotel.Users;
using Plus.HabboHotel.Users.Authentication;
using Plus.HabboHotel.Users.Inventory.Furniture;
using Plus.Plugin.Protocol;

namespace Plus.Plugins;

public enum PluginChatKind : byte
{
    Talk,
    Shout,
    Whisper,
}

/// <summary>
/// Where the game tells plugins what happened and asks them before it acts.
/// Every member is fast and never throws, also when no plugin runs.
/// </summary>
public interface IGamePlugins
{
    /// <summary>The player is logged in and the client can show what a plugin sends.</summary>
    void PlayerLoggedIn(Habbo habbo);

    void PlayerLoggedOut(Habbo habbo);

    void PlayerEnteredRoom(Habbo habbo, Room room, RoomUser avatar);

    void PlayerLeftRoom(RoomUser avatar, Room room);

    /// <summary>The player said this line in the room, or whispered it to another player.</summary>
    /// <param name="target">The player that a whisper is for. Null when that player ignores the sender and so did not see the line.</param>
    /// <param name="heardBy">The players the hotel sent the line to.</param>
    void PlayerChatted(Habbo habbo, Room room, string text, PluginChatKind kind, Habbo? target = null, IReadOnlyList<int>? heardBy = null);

    /// <summary>True when a plugin asked for chat lines. The game does not collect who heard a line before.</summary>
    bool WantsChat { get; }

    /// <summary>
    /// Asks the plugins before a chat line is shown. A plugin may change the text.
    /// Returns false when a plugin stopped the line. The player then has the plugin's reason as a whisper, when it gave one.
    /// </summary>
    bool PlayerChatting(Habbo habbo, Room room, PluginChatKind kind, ref string text);

    /// <summary>Asks the plugins before a player starts to walk. Returns false when a plugin stopped the walk.</summary>
    bool PlayerWalkRequested(Habbo habbo, Room room, int fromX, int fromY, int toX, int toY);

    /// <summary>
    /// The avatar of a player landed on a new tile. A lossy event: only a plugin that takes events at this moment gets it.
    /// It runs in the room pass, so it costs nothing when no plugin asked for it.
    /// </summary>
    void PlayerStepped(RoomUser avatar, Room room, int fromX, int fromY);

    void FurniPlaced(Habbo habbo, Room room, Item item);

    void FurniMoved(Habbo habbo, Room room, Item item, int fromX, int fromY);

    void FurniRotated(Habbo habbo, Room room, Item item, int oldRotation);

    void FurniPickedUp(Habbo habbo, Room room, Item item);

    /// <summary>A player used a furni. A click that only makes the player walk to the furni is not a use.</summary>
    void FurniUsed(Habbo habbo, Room room, Item item);

    void PurchaseCompleted(Habbo habbo, PluginPurchase purchase);

    void TradeCompleted(Habbo first, Habbo second, Room room);

    void AchievementUnlocked(Habbo habbo, string achievement, int level);

    /// <summary>True when a plugin asked for score changes. A room keeps no scores to tell before.</summary>
    bool WantsGameScores { get; }

    /// <param name="scorer">The avatar that changed the score, when one did.</param>
    void GameScoreChanged(Room room, Team team, int score, RoomUser? scorer);

    void RoomLoaded(Room room);

    /// <summary>A ball went into the goal of a team. The kicker is the avatar that kicked it last, when there is one.</summary>
    void BallScored(Room room, Item ball, Team team, RoomUser? kicker) { }

    /// <summary>
    /// A named message from the client of a player, for a plugin or for the plugin layer itself (names that start with <c>volt.</c>).
    /// A message that fails a check is dropped and counted. It never disconnects the player.
    /// </summary>
    void ClientMessage(Habbo habbo, string name, int request, ReadOnlySpan<byte> body);

    /// <summary>The avatar of a player went idle or woke up.</summary>
    void PlayerIdleChanged(RoomUser avatar, Room room, bool idle);

    /// <summary>The name, look, gender or motto of a player who is online changed.</summary>
    void PlayerProfileChanged(Habbo habbo);

    /// <summary>True when a running plugin answers this question. The game checks it before work that only the question needs.</summary>
    bool Asks(PluginQuestion question);

    /// <summary>
    /// Asks the plugins before a player uses a furni. Returns false when a plugin stopped the use.
    /// The player then has the plugin's reason as a whisper, when it gave one. A furni whose id does not fit the SDK is not asked about.
    /// </summary>
    bool FurniUsing(Habbo habbo, Room room, Item item);

    /// <summary>Asks the plugins before a player places a furni from the inventory, with the tile and rotation that the player asked for.</summary>
    bool FurniPlacing(Habbo habbo, Room room, ItemDefinition definition, int x, int y, int rotation);

    /// <summary>Asks the plugins before a player moves or turns a furni in a room.</summary>
    bool FurniMoving(Habbo habbo, Room room, Item item, int x, int y, int rotation);

    /// <summary>Asks the plugins before a player buys a catalog offer. The player gets the plugin's reason as an alert.</summary>
    /// <param name="amount">How many times the offer is bought.</param>
    bool Purchasing(Habbo habbo, int pageId, int offerId, string offerName, int amount);

    /// <summary>Asks the plugins before a player enters a room. The player gets the plugin's reason as an alert.</summary>
    bool RoomEntering(Habbo habbo, Room room);

    /// <summary>
    /// What plugins draw in a photo of the room where the player is. The wait is short: a plugin that does not answer in time is left out.
    /// </summary>
    Task<IReadOnlyList<PluginPhoto>> PhotoAsync(Habbo habbo) => Task.FromResult<IReadOnlyList<PluginPhoto>>([]);
}

/// <param name="Id">The plugin.</param>
/// <param name="Data">The JSON object that the client part of the plugin gets when it draws in the photo.</param>
public sealed record PluginPhoto(string Id, JsonElement Data);

/// <summary>The questions that the game asks plugins before an action.</summary>
public enum PluginQuestion : ushort
{
    FurniUsing = PluginHookType.FurniUsing,
    FurniPlacing = PluginHookType.FurniPlacing,
    FurniMoving = PluginHookType.FurniMoving,
    Purchasing = PluginHookType.Purchasing,
    RoomEntering = PluginHookType.RoomEntering,
}

/// <param name="Amount">How many times the offer was bought.</param>
/// <param name="Credits">The credits paid for all of them.</param>
/// <param name="Points">The points of <paramref name="PointsType"/> paid for all of them.</param>
public readonly record struct PluginPurchase(int PageId, int OfferId, string OfferName, int Amount, int Credits, int Points, int PointsType);

/// <summary>
/// Keeps the events about one player in an order that plugins can rely on:
/// logged in, then rooms entered and left one at a time, then logged out.
/// </summary>
public sealed class GamePlugins(ILogger<GamePlugins>? logger = null) : IGamePlugins
{
    private readonly Lock _order = new();
    private readonly Dictionary<int, Presence> _online = [];
    private volatile IPluginEvents? _events;

    internal void Attach(IPluginEvents events) => _events = events;

    /// <summary>The gate through which Wired boxes of plugins ask their plugin. Null in a hotel whose plugin system is off.</summary>
    internal Plus.HabboHotel.Items.Wired.Plugins.IPluginHookGate? WiredGate { get; set; }

    /// <summary>
    /// Gives the players who are online to <paramref name="use"/>. No event about a player is sent while it runs,
    /// so the list and the events after it fit together.
    /// </summary>
    internal void WithOnlinePlayers(Action<IReadOnlyList<PlayerSnapshot>> use)
    {
        lock (_order) {
            use(_online.Values.Select(presence => Snapshot(presence.Habbo, presence.RoomId)).ToArray());
        }
    }

    /// <summary>The same list, with the ids of the players whose avatar is idle.</summary>
    internal void WithOnlinePlayers(Action<IReadOnlyList<PlayerSnapshot>, IReadOnlyList<int>> use)
    {
        lock (_order) {
            use(_online.Values.Select(presence => Snapshot(presence.Habbo, presence.RoomId)).ToArray(),
                _online.Values.Where(presence => presence.Avatar is { IsAsleep: true }).Select(presence => presence.Habbo.Id).ToArray());
        }
    }

    public void PlayerLoggedIn(Habbo habbo)
    {
        try {
            lock (_order) {
                // A session that ended while it logged in is never told. Its logout came first and found nothing to end.
                if (habbo.HasDisconnected || habbo.Client?.Closed.IsCancellationRequested == true) {
                    return;
                }

                if (_online.TryGetValue(habbo.Id, out var known)) {
                    if (ReferenceEquals(known.Habbo, habbo)) {
                        return;
                    }

                    // The account logged in again before its old session was done. For plugins the old session ends first.
                    End(known);
                }

                _online[habbo.Id] = new(habbo);
                habbo.Plugins = this;
                _events?.PlayerLoggedIn(Snapshot(habbo, 0));
            }
        }
        catch (Exception e) {
            Report(e);
        }
    }

    public void PlayerLoggedOut(Habbo habbo)
    {
        try {
            lock (_order) {
                if (_online.TryGetValue(habbo.Id, out var known) && ReferenceEquals(known.Habbo, habbo)) {
                    End(known);
                }
            }
        }
        catch (Exception e) {
            Report(e);
        }
    }

    public void PlayerEnteredRoom(Habbo habbo, Room room, RoomUser avatar)
    {
        try {
            lock (_order) {
                // An avatar that is already removed has number -1. Its removal came first and found nothing to leave.
                if (!_online.TryGetValue(habbo.Id, out var known) || !ReferenceEquals(known.Habbo, habbo) || ReferenceEquals(known.Avatar, avatar)
                    || Volatile.Read(ref avatar.InternalRoomId) < 0) {
                    return;
                }

                Leave(known);
                known.Avatar = avatar;
                known.RoomId = (int)room.Id;
                _events?.PlayerEnteredRoom(habbo.Id, known.RoomId, room.Name ?? "", room.OwnerId, room.OwnerName ?? "");
            }
        }
        catch (Exception e) {
            Report(e);
        }
    }

    public void PlayerLeftRoom(RoomUser avatar, Room room)
    {
        try {
            lock (_order) {
                if (_online.TryGetValue(avatar.UserId, out var known) && ReferenceEquals(known.Avatar, avatar)) {
                    Leave(known);
                }
            }
        }
        catch (Exception e) {
            Report(e);
        }
    }

    public void PlayerChatted(Habbo habbo, Room room, string text, PluginChatKind kind, Habbo? target = null, IReadOnlyList<int>? heardBy = null)
    {
        try {
            if (Wanted(PluginEventType.PlayerChatted) is not { } events) {
                return;
            }

            lock (_order) {
                // A line is told between "entered" and "left" of that room, never outside. A line said in the moment the player leaves is not told.
                if (_online.TryGetValue(habbo.Id, out var known) && ReferenceEquals(known.Habbo, habbo) && known.Avatar != null && known.RoomId == (int)room.Id) {
                    events.PlayerChatted(habbo.Id, known.RoomId, text, (byte)kind, target?.Id ?? 0, heardBy);
                }
            }
        }
        catch (Exception e) {
            Report(e);
        }
    }

    public bool WantsChat => Wanted(PluginEventType.PlayerChatted) != null;

    public bool PlayerChatting(Habbo habbo, Room room, PluginChatKind kind, ref string text)
    {
        string? reason = null;

        try {
            if (_events?.PlayerChatting(habbo.Id, (int)room.Id, text, (byte)kind) is not { } decision) {
                return true;
            }

            if (decision.Cancelled) {
                reason = decision.Reason;
            }
            else {
                text = decision.Text;
            }
        }
        catch (Exception e) {
            Report(e);
        }

        return reason == null || !Tell(habbo, reason);
    }

    public bool PlayerWalkRequested(Habbo habbo, Room room, int fromX, int fromY, int toX, int toY)
    {
        string? reason = null;

        try {
            if (_events?.PlayerWalkRequested(habbo.Id, (int)room.Id, fromX, fromY, toX, toY) is { Cancelled: true } decision) {
                reason = decision.Reason;
            }
        }
        catch (Exception e) {
            Report(e);
        }

        return reason == null || !Tell(habbo, reason);
    }

    public void PlayerStepped(RoomUser avatar, Room room, int fromX, int fromY)
    {
        try {
            if (Wanted(PluginEventType.PlayerStepped) is not { } events) {
                return;
            }

            lock (_order) {
                if (_online.TryGetValue(avatar.UserId, out var known) && ReferenceEquals(known.Avatar, avatar) && known.RoomId == (int)room.Id) {
                    events.PlayerStepped(new StepLine(avatar.UserId, known.RoomId, avatar.VirtualId, fromX, fromY, avatar.X, avatar.Y));
                }
            }
        }
        catch (Exception e) {
            Report(e);
        }
    }

    public void FurniPlaced(Habbo habbo, Room room, Item item) => TellFurni(PluginEventType.FurniPlaced, habbo, room, item, 0, 0, 0);

    public void FurniMoved(Habbo habbo, Room room, Item item, int fromX, int fromY) => TellFurni(PluginEventType.FurniMoved, habbo, room, item, fromX, fromY, 0);

    public void FurniRotated(Habbo habbo, Room room, Item item, int oldRotation) => TellFurni(PluginEventType.FurniRotated, habbo, room, item, 0, 0, oldRotation);

    public void FurniPickedUp(Habbo habbo, Room room, Item item) => TellFurni(PluginEventType.FurniPickedUp, habbo, room, item, 0, 0, 0);

    public void FurniUsed(Habbo habbo, Room room, Item item) => TellFurni(PluginEventType.FurniUsed, habbo, room, item, 0, 0, 0);

    public void PurchaseCompleted(Habbo habbo, PluginPurchase purchase)
    {
        try {
            if (Wanted(PluginEventType.PurchaseCompleted) is not { } events) {
                return;
            }

            lock (_order) {
                if (IsOnline(habbo)) {
                    events.PurchaseCompleted(new PurchaseLine(habbo.Id, purchase.PageId, purchase.OfferId, purchase.OfferName, purchase.Amount, purchase.Credits,
                        purchase.Points, purchase.PointsType));
                }
            }
        }
        catch (Exception e) {
            Report(e);
        }
    }

    public void TradeCompleted(Habbo first, Habbo second, Room room)
    {
        try {
            if (Wanted(PluginEventType.TradeCompleted) is not { } events) {
                return;
            }

            lock (_order) {
                if (IsOnline(first) && IsOnline(second)) {
                    events.TradeCompleted(first.Id, second.Id, (int)room.Id);
                }
            }
        }
        catch (Exception e) {
            Report(e);
        }
    }

    public void AchievementUnlocked(Habbo habbo, string achievement, int level)
    {
        try {
            if (Wanted(PluginEventType.AchievementUnlocked) is not { } events) {
                return;
            }

            lock (_order) {
                if (IsOnline(habbo)) {
                    events.AchievementUnlocked(habbo.Id, achievement, level);
                }
            }
        }
        catch (Exception e) {
            Report(e);
        }
    }

    public bool WantsGameScores => Wanted(PluginEventType.GameScoreChanged) != null;

    public void GameScoreChanged(Room room, Team team, int score, RoomUser? scorer)
    {
        try {
            if (Wanted(PluginEventType.GameScoreChanged) is not { } events) {
                return;
            }

            lock (_order) {
                // A score is about the room. The player who scored is told only when plugins know the player as online.
                var player = scorer is { IsBot: false } && _online.TryGetValue(scorer.UserId, out var known)
                    && (ReferenceEquals(known.Avatar, scorer) || ReferenceEquals(scorer.GetClient()?.GetHabbo(), known.Habbo)) ? scorer.UserId : 0;
                events.GameScoreChanged((int)room.Id, (byte)team, score, player);
            }
        }
        catch (Exception e) {
            Report(e);
        }
    }

    public void BallScored(Room room, Item ball, Team team, RoomUser? kicker)
    {
        try {
            if (ball.Id > int.MaxValue || Wanted(PluginEventType.BallScored) is not { } events) {
                return;
            }

            lock (_order) {
                // A goal is about the room. The kicker is told only when plugins know the player as online.
                var player = kicker is { IsBot: false } && _online.TryGetValue(kicker.UserId, out var known)
                    && (ReferenceEquals(known.Avatar, kicker) || ReferenceEquals(kicker.GetClient()?.GetHabbo(), known.Habbo)) ? kicker.UserId : 0;
                events.BallScored(new BallGoal((int)room.Id, Furni(ball), (byte)team, player));
            }
        }
        catch (Exception e) {
            Report(e);
        }
    }

    public void RoomLoaded(Room room)
    {
        try {
            Wanted(PluginEventType.RoomLoaded)?.RoomLoaded((int)room.Id, room.Name ?? "", room.OwnerId, room.OwnerName ?? "");
        }
        catch (Exception e) {
            Report(e);
        }
    }

    public void ClientMessage(Habbo habbo, string name, int request, ReadOnlySpan<byte> body)
    {
        try {
            // Without a plugin process no plugin is in the list, so no message has a receiver.
            if (Running() is not { } events) {
                return;
            }

            // A message goes in one order with the events about the player, so a plugin never gets one before the login.
            lock (_order) {
                if (IsOnline(habbo)) {
                    events.ClientMessage(habbo.Id, name, request, body);
                }
            }
        }
        catch (Exception e) {
            Report(e);
        }
    }

    public void PlayerIdleChanged(RoomUser avatar, Room room, bool idle)
    {
        try {
            if (Running() is not { } events) {
                return;
            }

            lock (_order) {
                if (_online.TryGetValue(avatar.UserId, out var known) && ReferenceEquals(known.Avatar, avatar) && known.RoomId == (int)room.Id) {
                    events.PlayerIdleChanged(avatar.UserId, idle);
                }
            }
        }
        catch (Exception e) {
            Report(e);
        }
    }

    public void PlayerProfileChanged(Habbo habbo)
    {
        try {
            if (Running() is not { } events) {
                return;
            }

            lock (_order) {
                if (IsOnline(habbo)) {
                    var snapshot = Snapshot(habbo, 0);
                    events.PlayerChanged(new PlayerChange(habbo.Id, snapshot.Name, snapshot.Look, snapshot.Gender, snapshot.Motto));
                }
            }
        }
        catch (Exception e) {
            Report(e);
        }
    }

    public bool Asks(PluginQuestion question) => Asking((PluginHookType)question) != null;

    public bool FurniUsing(Habbo habbo, Room room, Item item)
    {
        HookDecision decision = default;

        try {
            if (item.Id <= int.MaxValue && Asking(PluginHookType.FurniUsing) is { } events) {
                decision = events.FurniUsing(new FurniChange(habbo.Id, (int)room.Id, Furni(item), 0, 0, 0));
            }
        }
        catch (Exception e) {
            Report(e);
        }

        return Allows(habbo, decision, alert: false);
    }

    public bool FurniPlacing(Habbo habbo, Room room, ItemDefinition definition, int x, int y, int rotation)
    {
        HookDecision decision = default;

        try {
            if (definition.Id <= int.MaxValue && Asking(PluginHookType.FurniPlacing) is { } events) {
                var furni = new FurniDefinitionSnapshot((int)definition.Id, definition.ItemName ?? "", definition.PublicName ?? "",
                    definition.Type == ItemType.Wall ? (byte)1 : (byte)0, definition.SpriteId, definition.InteractionName ?? "", definition.Width, definition.Length,
                    definition.Height, definition.Stackable, definition.Walkable, definition.IsSeat);
                decision = events.FurniPlacing(new FurniPlacement(habbo.Id, (int)room.Id, furni, x, y, rotation));
            }
        }
        catch (Exception e) {
            Report(e);
        }

        return Allows(habbo, decision, alert: false);
    }

    public bool FurniMoving(Habbo habbo, Room room, Item item, int x, int y, int rotation)
    {
        HookDecision decision = default;

        try {
            if (item.Id <= int.MaxValue && Asking(PluginHookType.FurniMoving) is { } events) {
                decision = events.FurniMoving(new FurniMove(habbo.Id, (int)room.Id, Furni(item), x, y, rotation));
            }
        }
        catch (Exception e) {
            Report(e);
        }

        return Allows(habbo, decision, alert: false);
    }

    public bool Purchasing(Habbo habbo, int pageId, int offerId, string offerName, int amount)
    {
        HookDecision decision = default;

        try {
            if (Asking(PluginHookType.Purchasing) is { } events) {
                decision = events.Purchasing(new PurchaseRequest(habbo.Id, pageId, offerId, offerName ?? "", amount));
            }
        }
        catch (Exception e) {
            Report(e);
        }

        return Allows(habbo, decision, alert: true);
    }

    public bool RoomEntering(Habbo habbo, Room room)
    {
        HookDecision decision = default;

        try {
            if (Asking(PluginHookType.RoomEntering) is { } events) {
                decision = events.RoomEntering(new PlayerRoomEntry(habbo.Id, (int)room.Id, room.Name ?? "", room.OwnerId, room.OwnerName ?? ""));
            }
        }
        catch (Exception e) {
            Report(e);
        }

        return Allows(habbo, decision, alert: true);
    }

    public async Task<IReadOnlyList<PluginPhoto>> PhotoAsync(Habbo habbo)
    {
        try {
            if (Running() is not { } events) {
                return [];
            }

            Task<IReadOnlyList<PluginPhoto>> photos;

            // The questions go in one order with the events about the player, so a plugin knows the room of the photo.
            lock (_order) {
                if (!IsOnline(habbo)) {
                    return [];
                }

                photos = events.PhotoAsync(habbo.Id);
            }

            return await photos;
        }
        catch (Exception e) {
            Report(e);

            return [];
        }
    }

    /// <summary>The plugin layer when a running plugin answers this question, or null. Nothing of the question is built before.</summary>
    private IPluginEvents? Asking(PluginHookType type)
    {
        try {
            return _events is { } events && events.Asks(type) ? events : null;
        }
        catch (Exception e) {
            Report(e);

            return null;
        }
    }

    /// <summary>False when a plugin stopped the action. The player then gets the reason, outside a room as an alert.</summary>
    private bool Allows(Habbo habbo, HookDecision decision, bool alert) => !decision.Cancelled || !Tell(habbo, decision.Reason ?? "", alert);

    /// <summary>The plugin layer while a plugin process runs, or null. A state update is not built before.</summary>
    private IPluginEvents? Running()
    {
        try {
            return _events is { HasProcesses: true } events ? events : null;
        }
        catch (Exception e) {
            Report(e);

            return null;
        }
    }

    /// <summary>The plugin layer when a plugin asked for this event, or null. Nothing of an event is built before.</summary>
    private IPluginEvents? Wanted(PluginEventType type)
    {
        try {
            return _events is { } events && events.Wants(type) ? events : null;
        }
        catch (Exception e) {
            Report(e);

            return null;
        }
    }

    /// <summary>True when plugins know this session as online. Runs under the order lock.</summary>
    private bool IsOnline(Habbo habbo) => _online.TryGetValue(habbo.Id, out var known) && ReferenceEquals(known.Habbo, habbo);

    /// <summary>A furni whose id does not fit the SDK gives no event.</summary>
    private void TellFurni(PluginEventType type, Habbo habbo, Room room, Item item, int fromX, int fromY, int oldRotation)
    {
        try {
            if (item.Id > int.MaxValue || Wanted(type) is not { } events) {
                return;
            }

            var change = new FurniChange(habbo.Id, (int)room.Id, Furni(item), fromX, fromY, oldRotation);

            lock (_order) {
                if (IsOnline(habbo)) {
                    events.FurniChanged(type, change);
                }
            }
        }
        catch (Exception e) {
            Report(e);
        }
    }

    internal static FurniSnapshot Furni(Item item)
    {
        var definition = item.Definition;

        // As on the game map: a furni turned a quarter covers its length along X, and a diagonal counts as the next quarter.
        var quarter = (item.Rotation % 2 == 1 ? (item.Rotation + 1) % 8 : item.Rotation) is 2 or 6;
        var (width, length) = quarter ? (definition.Length, definition.Width) : (definition.Width, definition.Length);

        return new((int)item.Id, (int)definition.Id, definition.ItemName ?? "", definition.InteractionName ?? "", item.GetX, item.GetY, width, length, item.GetZ,
            item.Rotation, item.HoldsGift ? "" : item.LegacyDataString, item.OwnerId <= int.MaxValue ? (int)item.OwnerId : 0);
    }

    private void End(Presence presence)
    {
        _online.Remove(presence.Habbo.Id);
        Leave(presence);
        _events?.PlayerLoggedOut(Snapshot(presence.Habbo, 0));
    }

    private void Leave(Presence presence)
    {
        if (presence.Avatar == null) {
            return;
        }

        var room = presence.RoomId;
        presence.Avatar = null;
        presence.RoomId = 0;
        _events?.PlayerLeftRoom(presence.Habbo.Id, room);
    }

    private const int LongestReason = 512;

    /// <summary>
    /// Tells the player why a plugin stopped the action, as a whisper or as an alert. Returns true always: a reason that cannot be sent does not let the action through.
    /// </summary>
    private bool Tell(Habbo habbo, string reason, bool alert = false)
    {
        try {
            // The reason is a text of a plugin for a client. It is cut like a chat line that is too long.
            if (reason.Length > LongestReason) {
                reason = reason[..LongestReason];
            }

            if (reason.Length > 0 && alert) {
                habbo.Client?.SendNotification(reason);
            }
            else if (reason.Length > 0) {
                habbo.Client?.SendWhisper(reason);
            }
        }
        catch (Exception e) {
            Report(e);
        }

        return true;
    }

    // The hotel keeps the gender in either case. Plugins always get capitals.
    private static PlayerSnapshot Snapshot(Habbo habbo, int roomId) =>
        new(habbo.Id, habbo.Username ?? "", habbo.Look ?? "", (habbo.Gender ?? "").ToUpperInvariant(), habbo.Motto ?? "", roomId);

    private void Report(Exception e) => logger?.LogError(e, "The plugins could not be told or asked about something in the game");

    private sealed class Presence(Habbo habbo)
    {
        public Habbo Habbo { get; } = habbo;
        public RoomUser? Avatar { get; set; }
        public int RoomId { get; set; }
    }
}

/// <summary>Tells the plugins when a player's session ends.</summary>
internal sealed class PluginLogoutTask(IGamePlugins? plugins = null) : IAuthenticationTask
{
    public void UserLoggedOut(Habbo habbo) => plugins?.PlayerLoggedOut(habbo);
}
