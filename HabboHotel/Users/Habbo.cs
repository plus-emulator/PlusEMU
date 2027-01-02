using Plus.Communication.Packets;
using System.Collections;
using System.Collections.Concurrent;
using Plus.Communication.Packets.Outgoing.Handshake;
using Plus.Communication.Packets.Outgoing.Inventory.Purse;
using Plus.Communication.Packets.Outgoing.Notifications;
using Plus.Communication.Packets.Outgoing.Navigator;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.Communication.Packets.Outgoing.Rooms.Session;
using Plus.HabboHotel.Achievements;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Queue;
using Plus.HabboHotel.Rooms.Raids;
using Plus.HabboHotel.Rooms.Chat.Commands;
using Plus.HabboHotel.Subscriptions;
using Plus.HabboHotel.Users.Blocks;
using Plus.HabboHotel.Users.Clothing;
using Plus.HabboHotel.Users.Effects;
using Plus.HabboHotel.Users.Filtering;
using Plus.HabboHotel.Users.Ignores;
using Plus.HabboHotel.Users.Inventory;
using Plus.HabboHotel.Users.Messenger;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Users.Process;
using Plus.Utilities;

using Dapper;
using Plus.HabboHotel.Catalog.BuildersClub;

namespace Plus.HabboHotel.Users;

public class Habbo
{
    private IRoomVisitRecorder _roomVisits = null!;
    private IAchievementManager _roomAchievements = null!;
    private IGameClientManager? _clients;
    private IRoomManager? _rooms;
    private IBuildersClubService? _buildersClub;
    private IRoomEntryService? _roomEntry;
    private IRoomDataLoader? _roomData;
    private IRaidProtectionService? _raids;
    internal uint WiredRoomNetworkDestination { get; set; }
    internal uint WiredRoomEntrySourceRoomId { get; set; }
    internal uint WiredRoomEntryDestinationRoomId { get; set; }

    /// <summary>Set by a Teleport to Room forward: the effect the user wore before the teleport glow, given back after arriving.</summary>
    internal int? ForwardArrivalRestoreEffect { get; set; }
    public HabboStats? HabboStats { get; set; }

    private readonly DateTimeOffset? _cachedAt;

    public GameClient? Client { get; set; }

    /// <summary>Hears of changes to the name, look, gender and motto. Set when the session is logged in.</summary>
    internal Plus.Plugins.IGamePlugins? Plugins { get => Volatile.Read(ref _plugins); set => Volatile.Write(ref _plugins, value); }

    private Plus.Plugins.IGamePlugins? _plugins;

    /// <summary>Tells plugins that the name, look, gender or motto changed. Call it after each change.</summary>
    internal void ProfileChanged() => Plugins?.PlayerProfileChanged(this);

    public ClothingComponent? Clothing { get; set; }

    private bool _disconnected;
    private bool _disposed;
    internal bool AccessClosed => WalletClosed || _disposed;
    internal event EventHandler? Disposed;
    public EffectsComponent? Effects { get; set; }

    private bool _habboSaved;

    public IgnoresComponent? IgnoresComponent { get; set; }
    public PersonalWordFilter WordFilter { get; set; } = new([]);
    public PlayerBlocks Blocks { get; set; } = PlayerBlocks.None;
    public InventoryComponent? Inventory { get; set; }

    public HabboMessenger? Messenger { get; set; }

    public UserAccess Access { get; set; } = UserAccess.Empty;

    // Should be deleted / refactored to a standalone service; only InitProcess and OnDisconnect use it.
    private ProcessComponent? Process { get; set; }

    public ConcurrentDictionary<string, UserAchievement> Achievements = new();
    public ArrayList FavoriteRooms = new();
    public ConcurrentDictionary<int, int> Quests = new();

    public List<uint> RatedRooms = new();

    // TODO @80O: Convert to uint
    public int Id { get; set; }

    public string Username { get; set; } = string.Empty;

    public bool IsAmbassador => Access.Can(PermissionKeys.Ambassador);

    public string Motto { get; set; } = string.Empty;

    public string Look { get; set; } = string.Empty;

    public string Gender { get; set; } = string.Empty;

    internal DateTimeOffset? LastHabbiconTriggeredAt { get; set; }
    internal object WalletSync { get; } = new();
    internal object InventoryMutationSync { get; } = new();
    internal bool CurrencyPersistenceUncertain { get; set; }
    internal bool WalletClosed => _habboSaved || _disconnected || CurrencyPersistenceUncertain;

    /// <summary>True from the moment this session started to end.</summary>
    internal bool HasDisconnected => Volatile.Read(ref _disconnected);

    public int Credits { get; set; }

    // Every account starts at level 8, which gives its rooms the 3125 Wired execution cost cap.
    public const int DefaultAccountLevel = 8;

    public int AccountLevel { get; set; } = DefaultAccountLevel;

    // Activity point balances by type, from user_currencies.
    public UserCurrencies Currencies { get; } = new();

    public int Duckets { get => Currencies[ActivityPointType.Duckets]; set => Currencies[ActivityPointType.Duckets] = value; }

    public int Diamonds { get => Currencies[ActivityPointType.Diamonds]; set => Currencies[ActivityPointType.Diamonds] = value; }

    public int GotwPoints { get => Currencies[ActivityPointType.Gotw]; set => Currencies[ActivityPointType.Gotw] = value; }

    public uint HomeRoom { get; set; }

    /// <summary>The screens this player still has to finish.</summary>
    public Newcomers.NewcomerSteps NewcomerSteps { get; set; }

    /// <summary>The first days of this player. Null until the player enters a room.</summary>
    public Newcomers.Guide.NewcomerJourney? Journey { get; set; }

    public DateTimeOffset? LastOnlineAt { get; set; }
    public DateTimeOffset? AccountCreatedAt { get; set; }
    public int DailyRespectLimit => Access.Limit("limit.daily_respects", 10);

    public List<int> ClientVolume { get; set; } = new() { 0, 0, 0 };

    public DateTimeOffset? LastNameChangedAt { get; set; }

    public string? MachineId { get; set; }

    public bool ChatPreference { get; set; }

    public bool FocusPreference { get; set; }

    public WiredAccountPreferences WiredPreferences { get; set; } = WiredAccountPreferences.Default;

    public ChatDisplayPreferences ChatDisplay { get; set; } = ChatDisplayPreferences.Default;
    public KeyboardLayout KeyboardLayout { get; set; }

    public bool AllowTradingRequests { get; set; } = true;

    public bool AllowUserFollowing { get; set; }

    public bool AllowMessengerInvites { get; set; }

    public bool AllowPetSpeech { get; set; }

    public bool AllowBotSpeech { get; set; }

    public bool AllowConsoleMessages { get; set; } = true;

    public bool AllowGifts { get; set; }

    public bool AllowMimic { get; set; }

    public bool ReceiveWhispers { get; set; } = true;

    public bool IgnorePublicWhispers { get; set; }

    public const int FriendBarUiFlag = 1;

    /// <summary>The client's UI flag bits, stored as sent: 1 friend bar open, 2 room tools open, 4 skip custom window warnings.</summary>
    public int UiFlags { get; set; }

    public int TimeAfk { get; set; }

    public bool DisableForcedEffects { get; set; }

    public bool ChangingName { get; set; }

    public DateTimeOffset? FloodUntil { get; set; }

    public int BannedPhraseCount { get; set; }

    /// <summary>The room whose doorbell the user rang and still waits at.</summary>
    public uint DoorbellRoomId { get; set; }

    /// <summary>A doorbell answer or a resumed session opens this room for one entry.</summary>
    public uint AdmittedRoomId { get; set; }

    /// <summary>The place in the line of a full room. Such a player is not in a room, also while they watch it.</summary>
    public RoomQueuePlace? QueuePlace { get; internal set; }

    public int QuestLastCompleted { get; set; }

    public int MessengerSpamCount { get; set; }

    public double MessengerSpamTime { get; set; }

    public double TimeMuted { get; set; }

    public DateTimeOffset? TradingLockExpiresAt { get; set; }

    public DateTimeOffset SessionStartedAt { get; internal set; }
    // UserDataFactory sets this for a logged-in user; an offline snapshot has nothing to save through.
    private IUserPersistenceService? _persistence;
    internal IUserPersistenceService Persistence
    {
        get => _persistence ?? throw new InvalidOperationException("The user has no persistence service.");
        set => _persistence = value;
    }

    public uint TentId { get; set; }

    public uint HopperId { get; set; }

    public bool IsHopping { get; set; }

    public uint HoppingRoomId { get; set; }

    public uint TeleporterId { get; set; }

    public bool IsTeleporting { get; set; }

    public uint TeleportingRoomId { get; set; }

    public uint PendingFollowRoomId { get; set; }

    public bool HasSpoken { get; set; }

    public DateTimeOffset? AdvertisingReportAvailableAt { get; set; }

    public bool AdvertisingReported { get; set; }

    public bool AdvertisingReportedBlocked { get; set; }

    public bool WiredInteraction { get; set; }

    public int CustomBubbleId { get; set; }

    public int FastfoodScore { get; set; }

    public int PetId { get; set; }

    public int CreditsUpdateTick { get; set; }

    public ICommandBase? ChatCommand { get; set; }

    internal object GiftPurchaseSync { get; } = new();
    public DateTimeOffset? LastGiftPurchasedAt { get; set; }

    public DateTimeOffset? LastMottoUpdatedAt { get; set; }

    public DateTimeOffset? LastClothingUpdatedAt { get; set; }

    public int GiftPurchasingWarnings { get; set; }

    public int MottoUpdateWarnings { get; set; }

    public int ClothingUpdateWarnings { get; set; }

    public bool SessionGiftBlocked { get; set; }

    public bool SessionMottoBlocked { get; set; }

    public bool SessionClothingBlocked { get; set; }

    /// <summary>The client appends each collectibles list it gets, so after the first list only new collectibles are sent.</summary>
    public bool NftWardrobeListed { get; set; }

    [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(true, nameof(CurrentRoom))]
    public bool InRoom => CurrentRoom != null;

    public ConcurrentDictionary<int, byte> PurchasedChatStyles { get; } = new();

    public Room? CurrentRoom
    {
        get;
        set
        {
            if (field != value) {
                field = value;
                Client?.UpdateResumeState();
            }
        }
    }

    internal void Save()
    {
        lock (WalletSync) {
            if (_habboSaved) {
                return;
            }

            Persistence.Save(this);
            _habboSaved = true;
        }
    }

    public bool CacheExpiredAt(DateTimeOffset now) =>
        _cachedAt is not { } cachedAt || now - cachedAt >= TimeSpan.FromMinutes(30);

    public bool InitProcess(IUserProcessFactory factory)
    {
        lock (WalletSync) {
            if (WalletClosed) {
                return false;
            }

            Process = factory.Create();

            return Process.Init(this);
        }
    }

    [Obsolete("Use the authentication service to attach a session.")]
    public void Init(GameClient client) => AttachSession(client);

    internal void AttachSession(GameClient client)
    {
        Client = client;
        _disconnected = false;
    }


    public event EventHandler? Disconnected;
    public void OnDisconnect()
    {
        lock (WalletSync) {
            OnDisconnectCore();
        }
    }

    private void OnDisconnectCore()
    {
        if (_disconnected) {
            return;
        }

        _disconnected = true;
        Disconnected?.Invoke(this, EventArgs.Empty);

        try {
            if (Process != null) {
                Process.Dispose();
            }
        }
        catch { }

        // Unregister only after the wallet is saved: until then staff grants see the session and wait on WalletSync,
        // afterwards they write the saved row directly.
        try {
            if (!_habboSaved) {
                Save();
            }
        }
        finally {
            try {
                HotelClients.UnregisterClient(Client, Id, Username);
                Dispose();
            }
            finally {
                Client = null;
            }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        Disposed?.Invoke(this, EventArgs.Empty);

        // The session ends while it holds its wallet, so it does not wait for an entry that wants the same wallet.
        QueuePlace?.Queue.Leave(QueuePlace);
        QueuePlace = null;

        if (InRoom && CurrentRoom != null) {
            CurrentRoom.GetRoomUserManager().RemoveUserFromRoom(Client, false);
        }

        if (Effects != null) {
            Effects.Dispose();
        }

        if (Clothing != null) {
            Clothing.Dispose();
        }
    }

    public void CheckCreditsTimer(Plus.Core.Settings.ISettingsManager settings, IUserProcessStore store)
    {
        lock (WalletSync) {
            if (!WalletClosed) {
                CheckCreditsTimerCore(settings, store);
            }
        }
    }

    private void CheckCreditsTimerCore(Plus.Core.Settings.ISettingsManager settings, IUserProcessStore store)
    {
        try {
            CreditsUpdateTick--;

            if (CreditsUpdateTick <= 0) {
                var creditUpdate = Convert.ToInt32(settings.TryGetValue("user.currency_scheduler.credit_reward"));
                var ducketUpdate = Convert.ToInt32(settings.TryGetValue("user.currency_scheduler.ducket_reward"));
                creditUpdate = checked(creditUpdate + Access.Limit("limit.currency_credits", 0));
                ducketUpdate = checked(ducketUpdate + Access.Limit("limit.currency_duckets", 0));
                var interval = Convert.ToInt32(settings.TryGetValue("user.currency_scheduler.tick"));

                if (creditUpdate < 0 || ducketUpdate < 0) {
                    CreditsUpdateTick = interval;

                    return;
                }

                if (creditUpdate == 0 && ducketUpdate == 0) {
                    CreditsUpdateTick = interval;

                    return;
                }

                var credits = checked(Credits + creditUpdate);
                var duckets = checked(Duckets + ducketUpdate);

                if (!store.SaveCurrency(Id, credits, duckets)) {
                    return;
                }

                Credits = credits;
                Duckets = duckets;
                CreditsUpdateTick = interval;
                Client?.Send(new CreditBalanceComposer(Credits));
                Client?.Send(new HabboActivityPointNotificationComposer(Duckets, ducketUpdate));
            }
        }
        catch (Exception exception) {
            Plus.Core.ExceptionLogger.LogException(exception);
        }
    }


    public int GetQuestProgress(int p)
    {
        Quests.TryGetValue(p, out var progress);

        return progress;
    }

    public UserAchievement? GetAchievementData(string p)
    {
        Achievements.TryGetValue(p, out var achievement);

        return achievement;
    }

    public void SaveChatBubble(string customBubbleId) => SaveKey("bubble_id", customBubbleId);

    public void SaveKey(string key, string value)
    {
        Persistence.SetProfileValue(Id, key, value);
    }

    /// <summary>Sends the player to a room, as a staff summon does. A player in a room goes at once, and the client of any other player is told to go.</summary>
    public void GoToRoom(uint roomId)
    {
        if (!InRoom) {
            Client?.Send(new RoomForwardComposer(roomId));
        }
        else {
            PrepareRoom(roomId, "");
        }
    }

    public void PrepareRoom(uint id, string password, bool openConnection = true)
    {
        // A teleporter or hopper skips the door checks only for the room it leads to, and only for this entry.
        var arrival = TeleportingRoomId != 0 ? TeleportingRoomId : HoppingRoomId;
        TeleportingRoomId = 0;
        HoppingRoomId = 0;

        if (arrival != id) {
            EndTravel();
        }

        if (!OpenRoom(id, password, openConnection, arrival)) {
            EndTravel();
        }
    }

    private bool OpenRoom(uint id, string password, bool openConnection, uint arrival)
    {
        var networkDestination = WiredRoomNetworkDestination;
        var sourceRoomId = (IsTeleporting || IsHopping || networkDestination == id) ? CurrentRoom?.Id ?? 0 : 0;
        WiredRoomNetworkDestination = 0;
        WiredRoomEntrySourceRoomId = 0;
        WiredRoomEntryDestinationRoomId = 0;
        var admitted = AdmittedRoomId == id;
        AdmittedRoomId = 0;
        DoorbellRoomId = 0;

        if (Client == null || Client.GetHabbo() == null) {
            return false;
        }

        if (QueuePlace is { } place) {
            if (place.Queue.RoomId == id && place.Queue.Return(place)) {
                return false;
            }

            LeaveQueue();
        }

        if (Client.GetHabbo().InRoom) {
            var oldRoom = Client.GetHabbo().CurrentRoom;
            var users = oldRoom?.GetRoomUserManager();

            if (users != null) {
                users.RemoveUserFromRoom(Client, false);
            }
            else {
                Client.EndCameraContext();
                Client.GetHabbo().CurrentRoom = null;
            }
        }

        if (arrival != 0 && arrival != id) {
            Client.Send(new CloseConnectionComposer());

            return false;
        }

        if (RefusedBeforeLoad(Client, id, password, openConnection, arrival, admitted)) {
            return false;
        }

        if (!HotelRooms.TryLoadRoom(id, out var room)) {
            Client.Send(new CloseConnectionComposer());

            return false;
        }

        if (room.IsCrashed) {
            Client.SendNotification("This room has crashed! :(");
            Client.Send(new CloseConnectionComposer());

            return false;
        }

        var isAtArrival = arrival == id;
        var isFull = (room.UserCount >= room.UsersMax || room.Queue?.HasWaiting == true) && !Access.Can(PermissionKeys.RoomEnterFull) && Id != room.OwnerId;

        // Who comes through a teleporter is at the other end at once, so they do not stand in the line.
        if (isFull && (isAtArrival || Client.IsOlderClient || room.Queue is not { IsOpen: true })) {
            Client.Send(new CantConnectComposer(RoomConnectionError.Full));
            Client.Send(new CloseConnectionComposer());

            return false;
        }

        var answer = AskAtDoor(room, password, isAtArrival || admitted);

        if (answer == RoomDoorAnswer.BlockedByOwner) {
            RefuseBlocked(Client, id, openConnection);

            return false;
        }

        if (answer is RoomDoorAnswer.Banned or RoomDoorAnswer.RaidGuard) {
            Client.Send(answer == RoomDoorAnswer.Banned ? new CantConnectComposer(RoomConnectionError.Banned) : new CantConnectComposer(RoomQueueError.RoomClosed));
            Client.Send(new CloseConnectionComposer());

            return false;
        }

        // A WIRED room forward opens the room without OpenConnection.
        if (openConnection) {
            Client.Send(new OpenConnectionComposer(room.Id));
        }

        if (answer == RoomDoorAnswer.Doorbell && room.UserCount > 0) {
            DoorbellRoomId = room.Id;
            Client.Send(new DoorbellComposer(""));
            room.SendPacket(new DoorbellComposer(Client.GetHabbo().Username), true);

            return false;
        }

        if (answer != RoomDoorAnswer.Open) {
            Client.Send(answer == RoomDoorAnswer.WrongPassword ? new GenericErrorComposer(GenericError.WrongRoomPassword) : new FlatAccessDeniedComposer(room.Id, ""));
            Client.Send(new CloseConnectionComposer());

            return false;
        }

        // The owner sent the others through these ways, so they are not newcomers who can be a raid.
        var isSent = isAtArrival || admitted || networkDestination == id;

        if (isFull && room.Queue is { } queue) {
            if (queue.Join(Client, password, admitted)) {
                ReportArrival(Client, room, isSent);
            }

            return false;
        }

        // Asked after every check of the room, so a stopped entry ends like an entry that the room refuses.
        if (room.Plugins?.RoomEntering(this, room) == false) {
            Client.Send(new CloseConnectionComposer());

            return false;
        }

        var client = Client;
        WiredRoomNetworkDestination = networkDestination == id ? id : 0;
        WiredRoomEntrySourceRoomId = sourceRoomId;
        WiredRoomEntryDestinationRoomId = id;

        if (!EnterRoom(room)) {
            WiredRoomNetworkDestination = 0;
            WiredRoomEntrySourceRoomId = 0;
            WiredRoomEntryDestinationRoomId = 0;
            Client.Send(new CloseConnectionComposer());

            return false;
        }

        ReportArrival(client, room, isSent);

        return true;
    }

    private void ReportArrival(GameClient client, Room room, bool isSent)
    {
        if (!isSent && _raids is { } raids) {
            _ = Report();
        }

        async Task Report()
        {
            try {
                await raids.Arrived(room, client);
            }
            catch (Exception error) {
                Plus.Core.ExceptionLogger.LogException(error);
            }
        }
    }

    // A room that is not loaded has nobody inside, so its row answers the full, block, doorbell and password checks without loading it.
    private bool RefusedBeforeLoad(GameClient client, uint id, string password, bool openConnection, uint arrival, bool admitted)
    {
        if (_roomData == null || HotelRooms.TryGetRoom(id, out _) || !_roomData.TryGetData(id, out var data)) {
            return false;
        }

        if (data.UsersMax <= 0 && !Access.Can(PermissionKeys.RoomEnterFull) && Id != data.OwnerId) {
            client.Send(new CantConnectComposer(RoomConnectionError.Full));
            client.Send(new CloseConnectionComposer());

            return true;
        }

        if (BlockPolicy.RefusesRoom(this, data.OwnerId)) {
            RefuseBlocked(client, id, openConnection);

            return true;
        }

        var owner = (Id == data.OwnerId && data.Type == "private") || Access.Can(PermissionKeys.RoomOwnerAny);

        if (owner || admitted || arrival == id || Access.Can(PermissionKeys.RoomEnterLocked)) {
            return false;
        }

        var doorbell = data.Access == RoomAccess.Doorbell;

        if (!doorbell && (data.Access != RoomAccess.Password || !RoomDoor.IsWrongPassword(password, data.Password))) {
            return false;
        }

        if (openConnection) {
            client.Send(new OpenConnectionComposer(id));
        }

        client.Send(doorbell ? new FlatAccessDeniedComposer(id, "") : new GenericErrorComposer(GenericError.WrongRoomPassword));
        client.Send(new CloseConnectionComposer());

        return true;
    }

    private static void RefuseBlocked(GameClient client, uint id, bool openConnection)
    {
        if (openConnection) {
            client.Send(new OpenConnectionComposer(id));
        }

        client.Send(new CantConnectComposer(RoomConnectionError.BlockedByOwner));
        client.Send(new GenericErrorComposer(GenericError.BlockedByRoomOwner));
        client.Send(new CloseConnectionComposer());
    }

    /// <summary>Gives up the place in the line of a full room.</summary>
    public bool LeaveQueue()
    {
        if (QueuePlace is not { } place) {
            return false;
        }

        lock (place.EntrySync) {
            // The entry that just ended has put the player in the room.
            if (!ReferenceEquals(QueuePlace, place)) {
                return false;
            }

            QueuePlace = null;
            place.Queue.Leave(place);

            return true;
        }
    }

    internal RoomDoorAnswer AskAtDoor(Room room, string password, bool isAdmitted) => RoomDoor.Ask(this, room, password, isAdmitted, _buildersClub, _raids);

    private void EndTravel()
    {
        IsTeleporting = false;
        TeleporterId = 0;
        IsHopping = false;
        HopperId = 0;
    }

    public bool EnterRoom(Room? room)
    {
        if (room == null || Client == null || !room.TryBeginEntry()) {
            return false;
        }

        try {
            EnterOpenRoom(Client, room);
        }
        finally {
            room.EndEntry();
        }

        return true;
    }

    private void EnterOpenRoom(GameClient client, Room room)
    {
        // A repeated entry packet from a user who is already in the room changes nothing.
        if (room.GetRoomUserManager().GetRoomUserByHabbo(Id) is { } admitted && ReferenceEquals(admitted.GetClient(), client)) {
            return;
        }

        client.GetHabbo().CurrentRoom = room;
        RoomEntryService.SendRoomReady(client, room);
        _roomVisits.RecordEntry(client.GetHabbo().Id, room.RoomId);

        if (room.OwnerId != Id) {
            if (HabboStats is { } stats) {
                stats.RoomVisits += 1;
            }

            _roomAchievements.ProgressAchievement(client, "ACH_RoomEntry", 1);
        }

        // The server sends the room data right after opening it; the client asks for nothing.
        _roomEntry?.Enter(client);
    }

    // UserDataFactory wires every loaded user; a hand-built user has no hotel to unregister from or enter rooms in.
    private IGameClientManager HotelClients => _clients ?? throw new InvalidOperationException("The user is not connected to the hotel services.");
    private IRoomManager HotelRooms => _rooms ?? throw new InvalidOperationException("The user is not connected to the hotel services.");

    internal void SetHotelServices(IGameClientManager clients, IRoomManager rooms, IBuildersClubService? buildersClub = null, IRoomEntryService? roomEntry = null, IRoomDataLoader? roomData = null,
        IRaidProtectionService? raids = null)
    {
        _clients = clients;
        _rooms = rooms;
        _buildersClub = buildersClub;
        _roomEntry = roomEntry;
        _roomData = roomData;
        _raids = raids;
    }

    internal void SetRoomVisitRecorder(IRoomVisitRecorder roomVisits, IAchievementManager achievements)
    {
        _roomVisits = roomVisits;
        _roomAchievements = achievements;
    }
}
