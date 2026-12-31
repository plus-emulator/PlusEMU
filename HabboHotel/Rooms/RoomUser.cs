using System.Diagnostics.CodeAnalysis;
using Plus.HabboHotel.Permissions;
using System.Drawing;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.Rooms.Avatar;
using Plus.Communication.Packets.Outgoing.Rooms.Chat;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Modern.Actions;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Items.Wired.Speech;
using Plus.HabboHotel.Quests;
using Plus.HabboHotel.Rooms.AI;
using Plus.HabboHotel.Rooms.Chat.Emotions;
using Plus.HabboHotel.Rooms.Games.Freeze;
using Plus.HabboHotel.Rooms.Games.Teams;
using Plus.HabboHotel.Rooms.PathFinding;
using Plus.HabboHotel.Users;
using Plus.Utilities;
using Plus.Plugins;

namespace Plus.HabboHotel.Rooms;

public sealed record FootballGateOutfit(string BaseLook, string Look);

public partial class RoomUser
{
    private ActorMovementState? _movement;
    public ActorMovementState Movement => LazyInitializer.EnsureInitialized(ref _movement)!;

    public WiredRoomEntrySnapshot WiredRoomEntry { get; internal set; }

    /// <summary>A user forwarded by Teleport to Room glows for TicksLeft more room ticks, then wears Restore again.</summary>
    internal (int TicksLeft, int Restore)? ForwardArrivalEffect { get; set; }

    /// <summary>The effect furni the user holds from the walk on to the walk off.</summary>
    internal EffectFurniStay? EffectFurniStay { get; set; }

    /// <summary>Users who entered while this user's status was pending get this user's effect after that status.</summary>
    internal System.Collections.Concurrent.ConcurrentQueue<GameClient> EffectViewers { get; } = new();

    /// <summary>The effect and the achievement points an effect furni gives after the next status update of the user.</summary>
    internal int? EffectAfterStatus { get; set; }

    internal (string Group, int Amount)? AchievementAfterStatus { get; set; }

    /// <summary>The look a football gate put on, kept only while the user's own look is still the one it was made from.</summary>
    public FootballGateOutfit? FootballGateOutfit { get; set; }

    /// <summary>The look shown in this room: a football gate's outfit, or the user's own look.</summary>
    public string LookFor(Users.Habbo habbo) => FootballGateOutfit is { } outfit && outfit.BaseLook == habbo.Look ? outfit.Look : habbo.Look;
    private GameClient? _mClient;
    private Room? _mRoom;
    private readonly IChatEmotionsManager _chatEmotions;
    private readonly IRewardTrackManager _rewards;

    public bool AllowOverride;

    public FreezePowerUp BanzaiPowerUp;
    public BotAi? BotAi;
    public RoomBot? BotData;
    public bool CanWalk;
    internal AvatarHand Hand { get; }
    public int CarryItemId;
    public int CarryTimer;
    public int ChatSpamCount;
    public int ChatSpamTicks = 16;
    public ItemEffectType CurrentItemEffect;
    public int DanceId;
    public bool FastWalking = false;
    public int FreezeCounter;
    public bool Freezed;
    public bool FreezeInteracting;
    public int FreezeLives;
    public int FreezeExitTicks;
    public bool Frozen;
    public uint GateId;

    public int GoalX; //byte
    public int GoalY; //byte
    public int HabboId;
    public int HorseId = 0;
    public int IdleTime; //byte
    public bool InteractingGate;
    public int InternalRoomId;
    public bool IsAsleep;
    public bool IsJumping;
    public bool IsLying = false;

    public bool IsRolling = false;
    public bool IsSitting = false;
    public bool IsWalking;
    public int LastBubble = 0;
    public DateTimeOffset? LastInteractionAt;
    public Item? LastItem = null;

    public int LlPartner = 0;
    public int LockedTilesCount;
    public bool MoonwalkEnabled = false;

    public bool PathRecalcNeeded;
    public Pet? PetData;

    public int PrevTime;
    public bool RidingHorse = false;

    /// <summary>The horse this user is walking to in order to ride it.</summary>
    internal RoomUser? WalkingToHorse;

    /// <summary>Whether a user is walking to this horse to ride it.</summary>
    internal bool AwaitsRider;

    /// <summary>Whether this horse has a rider, also one who is still on the way.</summary>
    internal bool HasRider => RidingHorse || AwaitsRider;

    public int RidingEffect = HorseProducts.DefaultRidingEffect;

    // The swim effects. A swimming avatar cannot sit or lay.
    private static readonly int[] SwimEffects = [28, 29, 30, 185];
    public bool IsSwimming => !IsBot && GetClient()?.GetHabbo()?.Effects is { } effects && SwimEffects.Contains(effects.CurrentEffect);
    public int RollerDelay = 0;
    internal bool RollerSettling;
    internal PendingRollerLanding? PendingLanding;
    public uint RoomId;
    public int RotBody; //byte
    public int RotHead; //byte

    public bool SetStep;

    /// <summary>The effect a vending machine gave this user. It starts on the user's next step and stays until then.</summary>
    public int PendingVendingEffect;

    /// <summary>The effect this user got in this room from a vending machine or from the effects inventory. It ends when the user leaves the room.</summary>
    public int RoomEffect;
    public int SetX; //byte
    public int SetY; //byte
    public double SetZ;
    // Absolute Z set by :bh; furniture this user places or moves lands at it, ignoring the stack below.
    public double? BuildHeight;
    public bool ShieldActive;
    public int ShieldCounter;
    // The sign Wired still sees until SignExpiresAt; its "sign" status goes out in one status update only.
    public int? HeldSign;

    /// <summary>
    /// The last Wave or Respect expression and when Wired stops seeing it. The condition "user performs action" passes for these two shortly after the expression, though no status of them is left.
    /// </summary>
    internal (int Action, DateTimeOffset ExpiresAt)? RecentExpression { get; set; }
    public DateTimeOffset? SignExpiresAt;
    public bool SuperFastWalking = false;
    private sealed record TeamMembership(Team Value, long Revision);
    private TeamMembership? _teamMembership;
    public Team Team
    {
        get => Volatile.Read(ref _teamMembership)?.Value ?? Team.None;
        set
        {
            TeamMembership? previous;
            TeamMembership next;

            do {
                previous = Volatile.Read(ref _teamMembership);

                if ((previous?.Value ?? Team.None) == value) {
                    return;
                }

                next = new(value, checked((previous?.Revision ?? 0) + 1));
            } while (!ReferenceEquals(Interlocked.CompareExchange(ref _teamMembership, next, previous), previous));
        }
    }
    internal long TeamRevision => Volatile.Read(ref _teamMembership)?.Revision ?? 0;
    public int TeleDelay; //byte
    public bool TeleportEnabled;
    public double TimeInRoom;
    public bool UpdateNeeded;
    public int UserId;
    public int VirtualId;
    /// <summary>The room's <see cref="RoomUserManager.Visits"/> right after this user came in; 0 when unknown.</summary>
    internal int Visit { get; init; }

    public int X; //byte
    public int Y; //byte
    public double Z;

    public RoomUser(int habboId, uint roomId, int virtualId, Room room, GameClient? client,
        IChatEmotionsManager chatEmotions, IRewardTrackManager rewards)
    {
        Freezed = false;
        HabboId = habboId;
        RoomId = roomId;
        VirtualId = virtualId;
        IdleTime = 0;
        X = 0;
        Y = 0;
        Z = 0;
        PrevTime = 0;
        RotHead = 0;
        RotBody = 0;
        UpdateNeeded = true;
        Statusses = new();
        TeleDelay = -1;
        _mRoom = room;
        _mClient = client;
        _chatEmotions = chatEmotions;
        _rewards = rewards;
        Hand = new(this);
        AllowOverride = false;
        CanWalk = true;
        InternalRoomId = 0;
        CurrentItemEffect = ItemEffectType.None;
        FreezeLives = 0;
        InteractingGate = false;
        GateId = 0;
        LastInteractionAt = null;
        LockedTilesCount = 0;
        IsJumping = false;
        TimeInRoom = 0;
        TradeId = 0;
        TradePartner = 0;
        IsTrading = false;
    }

    public Point Coordinate => new(X, Y);

    public bool IsPet => IsBot && BotData.IsPet;

    /// <summary>Set only for a temporary player avatar of a plugin: a player avatar that has no session.</summary>
    internal TemporaryAvatar? Temporary { get; init; }

    // A bot or temporary player has no effects component; its effect is the last one sent for it.
    private int _botEffect;
    public int CurrentEffect => IsBot || Temporary != null ? _botEffect : GetClient()?.GetHabbo()?.Effects?.CurrentEffect ?? 0;

    public bool IsDancing
    {
        get
        {
            if (DanceId >= 1) {
                return true;
            }

            return false;
        }
    }

    public bool IsTrading { get; set; }

    public int TradePartner { get; set; }

    public int TradeId { get; set; }

    public Dictionary<string, string> Statusses { get; }
    //set { this._statusses = value; }

    public bool NeedsAutokick
    {
        get
        {
            if (IsBot || Temporary != null) {
                return false;
            }

            if (GetClient()?.GetHabbo() is not { } habbo) {
                return true;
            }

            var room = GetRoom();

            return room != null && room.Behavior.IdleAutokickTicks is { } ticks && IdleTime >= ticks && !IdleKickExemption.Applies(room, habbo);
        }
    }

    [MemberNotNullWhen(true, nameof(BotData))]
    public bool IsBot
    {
        get
        {
            if (BotData != null) {
                return true;
            }

            return false;
        }
    }

    public string GetUsername()
    {
        if (IsBot) {
            return string.Empty;
        }

        return GetClient()?.GetHabbo()?.Username ?? "Unknown User";
    }

    public void Dispose()
    {
        Statusses.Clear();
        Interlocked.Exchange(ref _mRoom, null);
        Interlocked.Exchange(ref _mClient, null);
    }

    public const int ChatBurst = 2;
    public const long ChatRefillMilliseconds = 600;
    private int _chatTokens = ChatBurst;
    private long? _chatSlot;

    public void CarryItem(int item) => Hand.Carry(item);

    // The effect the room shows while a Wired effect is in play, or null.
    private int? _shownEffect;
    // A packet changes the user's own effect while the room tick shows the Wired one.
    private readonly Lock _effectLock = new();
    private bool _wiredEffectPending;

    public GameClient? GetClient() => IsBot ? null : _mClient;

    /// <summary>The reward tracks this user progresses, for wired boxes that progress them.</summary>
    internal IRewardTrackManager RewardTracks => _rewards;

    internal bool IsAttachedTo(Room room) => ReferenceEquals(_mRoom, room);

    private Room? GetRoom() => _mRoom;

    // The room stays set until Dispose, also after the session left it.
    internal Room? AttachedRoom => _mRoom;
}
