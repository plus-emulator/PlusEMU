#!/usr/bin/env python3
"""Writes Plus.Plugin.Protocol/Messages.cs from the table below.

Run it from the repository root after you change a message:
    python3 tools/plugin-protocol/messages.py

Each row is: name, MessageKind member (None for a nested or body shape), fields. A field may have a default value.
A shape must come before the shapes that contain it.
"""
from pathlib import Path

SHAPES = [
    ("Hello", "Hello", "int Protocol, string Runtime, int ProcessId"),
    ("HostLimits", None, "int QueueStuckSeconds, int LogLinesPerMinute, int StartSeconds, bool Debug, int SaveMs, int LargestCallBytes"),
    ("PluginLoad", None, "ushort Index, string Id, string Version, string AssemblyPath, string DataDirectory"),
    ("Welcome", "Welcome", "int Protocol, HostLimits Limits, PluginLoad[] Plugins"),
    ("PluginLoaded", "PluginLoaded", "ushort Index, bool Ok, string Error"),
    ("Registration", None, "RegistrationKind Kind, string Name, string Text, string Usage, string Permission"),
    ("Register", "Register", "uint Correlation, ushort Plugin, Registration[] Items"),
    ("RegistrationOutcome", None, "bool Accepted, string Error, string Value"),
    ("RegisterResult", "RegisterResult", "uint Correlation, RegistrationOutcome[] Outcomes"),
    ("PlayerSnapshot", None, "int Id, string Name, string Look, string Gender, string Motto, int RoomId"),
    ("Invoke", "Invoke", "uint Correlation, ushort Plugin, InvokeKind Kind, byte[] Body"),
    ("CommandInvocation", None, "PlayerSnapshot Player, string Command, string[] Arguments"),
    ("RconInvocation", None, "string Command, string[] Arguments"),
    ("ValueChanged", None, "string Key, string Value"),
    ("InvokeResult", "InvokeResult", "uint Correlation, bool Ok, string Error"),
    ("Hook", "Hook", "uint Correlation, ushort Plugin, ushort Type, ushort Handler, byte[] Body"),
    ("HookResult", "HookResult", "uint Correlation, HookStatus Status, byte[] Body"),
    ("Call", "Call", "uint Correlation, ushort Plugin, CallKind Kind, byte Depth, byte[] Body"),
    ("CallResult", "CallResult", "uint Correlation, CallStatus Status, string Error, byte[] Body"),
    ("Ping", "Ping", "uint Correlation"),
    ("Pong", "Pong", "uint Correlation"),
    ("Running", "Running", "ushort Plugin, bool Active"),
    ("LogLine", None, "ushort Plugin, PluginLogLevel Level, string Message"),
    ("LogBatch", "Log", "LogLine[] Lines"),
    ("Fatal", "Fatal", "int Plugin, string Text"),
    ("Stuck", "Stuck", "ushort Plugin, int Seconds, string What"),
    ("HandlerFailed", "HandlerFailed", "ushort Plugin, string What, string Error"),
    ("Shutdown", "Shutdown", "bool Restarting"),
    ("PlayerText", None, "int PlayerId, string Text"),
    ("Event", "Event", "ushort Type, ushort Plugin, ulong Sequence, ulong Version, byte[] Body"),
    ("PlayersOnline", "PlayersOnline", "ushort Plugin, ulong Version, PlayerSnapshot[] Players, int[] Idle"),
    ("PlayersGone", "PlayersGone", "ushort Plugin, PlayerSnapshot[] Players"),
    ("PlayerRoomEntry", None, "int PlayerId, int RoomId, string RoomName, int OwnerId, string OwnerName"),
    ("PlayerRoomExit", None, "int PlayerId, int RoomId"),
    ("ChatLine", None, "int PlayerId, int RoomId, string Text, byte Kind, int TargetId, int[] HeardBy"),
    ("ChatAnswer", None, "bool Cancelled, string Reason, string Text"),
    ("WalkRequest", None, "int PlayerId, int RoomId, int FromX, int FromY, int ToX, int ToY, long SinceLastMicroseconds"),
    ("CancelAnswer", None, "bool Cancelled, string Reason"),
    ("StepLine", None, "int PlayerId, int RoomId, int Avatar, int FromX, int FromY, int ToX, int ToY"),
    ("FurniSnapshot", None, "int Id, int DefinitionId, string ItemName, string InteractionName, int X, int Y, int Width, int Length, double Height, int Rotation, string State, int OwnerId"),
    ("FurniChange", None, "int PlayerId, int RoomId, FurniSnapshot Furni, int FromX, int FromY, int OldRotation"),
    ("FurniMove", None, "int PlayerId, int RoomId, FurniSnapshot Furni, int X, int Y, int Rotation"),
    ("FurniDefinitionSnapshot", None, "int Id, string ItemName, string PublicName, byte Kind, int ClientId, string InteractionName, int Width, int Length, double Height, bool CanStack, bool CanWalk, bool CanSit"),
    ("FurniPlacement", None, "int PlayerId, int RoomId, FurniDefinitionSnapshot Furni, int X, int Y, int Rotation"),
    ("PurchaseLine", None, "int PlayerId, int PageId, int OfferId, string OfferName, int Amount, int Credits, int Points, int PointsType"),
    ("PurchaseRequest", None, "int PlayerId, int PageId, int OfferId, string OfferName, int Amount"),
    ("TradeLine", None, "int FirstId, int SecondId, int RoomId"),
    ("AchievementLine", None, "int PlayerId, string Achievement, int Level"),
    ("ScoreLine", None, "int RoomId, byte Team, int Score, int PlayerId"),
    ("RoomLoad", None, "int RoomId, string RoomName, int OwnerId, string OwnerName"),
    ("PlayerIdle", None, "int PlayerId, bool Idle"),
    ("PlayerChange", None, "int PlayerId, string Name, string Look, string Gender, string Motto"),
    ("Column", None, "string Name, ColumnType Type, int Length, byte KeyOrder, bool Index"),
    ("TableSchema", None, "string Name, bool PlayerData, Column[] Columns"),
    ("TableList", None, "TableSchema[] Tables"),
    ("Cell", None, "long Number, string Text"),
    ("Row", None, "Cell[] Cells"),
    ("TableQuery", None, "uint Transaction, string Table, TableOp Op, string Column, Cell[] Arguments, int Limit, bool Descending, Row[] Rows"),
    ("TableResult", None, "long Number, Row[] Rows"),
    ("TransactionRef", None, "uint Transaction"),
    ("PlayerDataRow", None, "ushort Table, int PlayerId, bool Exists, Cell[] Cells"),
    ("PlayerData", "PlayerData", "ushort Plugin, ulong Sequence, PlayerDataRow[] Rows"),
    ("PlayerDataSave", None, "uint Save, bool Last, ulong LastEvent, PlayerDataRow[] Rows"),
    ("RefusedRow", None, "ushort Table, int PlayerId, string Reason"),
    ("SaveResult", None, "RefusedRow[] Refused"),
    ("CurrencyChange", None, "int PlayerId, int Type, int Amount, string OnceKey, bool KeepForever"),
    ("BadgeChange", None, "int PlayerId, string Badge, bool Take, string OnceKey, bool KeepForever"),
    ("FurniGift", None, "int PlayerId, int DefinitionId, int Amount, string OnceKey, bool KeepForever"),
    ("LookChange", None, "int PlayerId, string Look, string Gender"),
    ("EffectGift", None, "int PlayerId, int EffectId, long Seconds"),
    ("EffectShow", None, "int PlayerId, int EffectId"),
    ("Sanction", None, "int PlayerId, long Seconds, string Reason"),
    ("BubbleText", None, "int PlayerId, string Text, string Image"),
    ("FurniCountQuery", None, "int PlayerId, int DefinitionId"),
    ("FurniCount", None, "int Count"),
    ("FurniDelete", None, "int PlayerId, int[] FurniIds"),
    ("CommandsQuery", None, "int PlayerId"),
    ("CommandRow", None, "string Name, string Usage, string Description"),
    ("CommandList", None, "CommandRow[] Commands"),
    ("FriendQuery", None, "int PlayerId, int OtherId"),
    ("FriendAnswer", None, "bool IsFriend"),
    ("FriendCategoryRow", None, "int Id, string Name"),
    ("FriendPlacement", None, "int FriendId, int CategoryId"),
    ("FriendCategoryList", None, "int PlayerId, FriendCategoryRow[] Categories, FriendPlacement[] Friends"),
    ("ProfileQuery", None, "int[] Ids, string Name"),
    ("PlayerProfileRow", None, "PlayerSnapshot Player, bool Online"),
    ("ProfileList", None, "PlayerProfileRow[] Players"),
    ("RightNumber", None, "string Key, int Value"),
    ("PlayerRightsRow", None, "int PlayerId, string[] Keys, RightNumber[] Numbers"),
    ("PlayerRights", "PlayerRights", "ushort Plugin, PlayerRightsRow[] Players"),
    ("ClientMessageIn", None, "int PlayerId, string Name, int Request, byte[] Body"),
    ("ClientReadyLine", None, "int PlayerId, string Version"),
    ("ClientMessageOut", None, "int PlayerId, string Name, int Request, bool TooLarge, byte[] Body"),
    ("ClientDropped", "ClientDropped", "ushort Plugin"),
    ("Handled", "Handled", "ushort Plugin, ulong Events, ulong Invokes"),
    # Wired boxes of plugins.
    ("WiredFieldSpec", None, "WiredFieldKind Kind, string Label, int Slot, int Min, int Max, int Default, string[] Options"),
    ("WiredBoxSpec", None, "string Name, WiredBoxKind Kind, ushort Handler, int Needs, bool Else, int MatchSlot, WiredEditorWay Way, string Editor, WiredFieldSpec[] Fields"),
    ("WiredBoxList", None, "WiredBoxSpec[] Boxes"),
    ("WiredBoxOutcomes", None, "RegistrationOutcome[] Outcomes"),
    ("WiredAvatar", None, "int Id, int PlayerId, string Name, int X, int Y, double Z, int Rotation, byte Team, int Effect, int HandItem, bool IsBot"),
    ("WiredTeam", None, "byte Team, int Score, int[] Members"),
    ("WiredHookRequest", None, "int RoomId, int[] Numbers, string Text, int[] FurniIds, int DelayMs, string EventKind, string EventText, byte EventTeam, long EventValue, string PluginTrigger, int Key, WiredAvatar[] Actors, FurniSnapshot[] EventFurni, int[] SelectedAvatars, int[] SelectedFurni, FurniSnapshot[] Picked, WiredAvatar[] Avatars, bool GameRunning, WiredTeam[] Teams"),
    ("WiredAction", None, "WiredActionKind Kind, int Avatar, int Furni, int X, int Y, int Number, string Text"),
    ("WiredHookAnswer", None, "byte[] Passes, WiredAction[] Actions"),
    ("WiredTriggerFire", None, "int RoomId, string Name, int Avatar, int Furni, int Key"),
    # Furniture of plugins: interactions, balls and furniture rows.
    ("FurniInteractionSpec", None, "string Name, ushort Handler, int Needs, FurniHookStep Steps"),
    ("BallSpec", None, "string Name, int KickPower, int DribblePower, int StepMilliseconds, string[] States, int AvatarPass, int AvatarStop, int AvatarBounce, int MaxTurns, int GoalFlashMilliseconds"),
    ("FurniRowSpec", None, "string ItemName, string InteractionName, string PublicName, byte Kind, int Width, int Length, bool CanWalk, bool CanSit, bool CanStack"),
    ("FurniRegistration", None, "FurniInteractionSpec[] Interactions, BallSpec[] Balls, FurniRowSpec[] Rows"),
    ("FurniRegistrationOutcomes", None, "RegistrationOutcome[] Interactions, RegistrationOutcome[] Balls, RegistrationOutcome[] Rows"),
    ("BallList", None, "BallSpec[] Balls"),
    ("FurniHookRequest", None, "FurniHookStep Step, int RoomId, FurniSnapshot Furni, WiredAvatar[] Avatar, int PlayerId, int Request, bool HasRights, int FromX, int FromY, int FromRotation"),
    ("BallGoal", None, "int RoomId, FurniSnapshot Ball, byte Team, int PlayerId"),
    # Rooms API of plugins.
    ("RoomQuery", None, "int RoomId"),
    ("RoomRow", None, "int Id, string Name, int OwnerId, string OwnerName"),
    ("TileRow", None, "int X, int Y, double Height, bool Walkable"),
    ("RoomSnapshotRow", None, "RoomRow Room, int Width, int Length, TileRow[] Tiles, WiredAvatar[] Avatars, FurniSnapshot[] Furni, bool GameRunning, WiredTeam[] Teams"),
    ("FurniPlaceRow", None, "int DefinitionId, int X, int Y, int Rotation, string State, bool HasHeight, double Height"),
    ("FurniPlaceBatch", None, "int RoomId, int PlayerId, FurniPlaceRow[] Furni"),
    ("FurniMoveRow", None, 'int FurniId, int X, int Y, int Rotation, string State = "", bool HasHeight = false, double Height = 0'),
    ("FurniMoveBatch", None, "int RoomId, int PlayerId, FurniMoveRow[] Furni"),
    ("FurniPickUpBatch", None, "int RoomId, int PlayerId, int[] FurniIds"),
    ("BatchFailure", None, "int Index, string Reason"),
    ("BatchAnswer", None, "int Done, BatchFailure[] Failures"),
    ("RoomCreation", None, "int OwnerId, string Name, string Model"),
    ("RoomCopyRequest", None, "int RoomId, int NewOwnerId, string Name, bool WithFurni"),
    ("RoomCopyAnswer", None, "int RoomId, int FurniCopied, int FurniLeftOut"),
    ("RoomOwnerChange", None, "int RoomId, int NewOwnerId"),
    ("PlayerSend", None, "int PlayerId, int RoomId"),
    ("FurniDefinitionQuery", None, "int Id, string ItemName"),
    ("CatalogQuery", None, "int AfterId"),
    ("CatalogPageRow", None, "int Id, int ParentId, string Caption, string[] Texts, string RequiredPermission = \"\", bool IsSwitchedOn = true, int RequiredClubLevel = 0"),
    ("CatalogPart", None, "int Revision, bool More, CatalogPageRow[] Pages"),
    ("WordFilterQuery", None, "int RoomId, string Text"),
    ("WordFilterAnswer", None, "string Text, bool HasBannedWord"),
    ("WordFilterHideQuery", None, "string Text, int[] PlayerIds"),
    ("WordFilterHideAnswer", None, "PlayerText[] Texts"),
    ("TemporaryAvatarRow", None, "byte Kind, string Name, string Look, string Gender, bool OnHorse"),
    ("TemporaryAvatarAdd", None, "int RoomId, bool HasTile, int X, int Y, int Rotation, TemporaryAvatarRow[] Avatars"),
    ("TemporaryAvatarIds", None, "int[] Ids"),
    ("TemporaryAvatarRemove", None, "int RoomId, bool All, int[] Ids"),
    ("TemporaryAvatarCount", None, "int Count"),
    ("TemporaryAvatarOrderRow", None, "int Avatar, bool HasTile, int X, int Y, string Say"),
    ("TemporaryAvatarOrderBatch", None, "int RoomId, TemporaryAvatarOrderRow[] Orders"),
]

# type: (write call, read call, smallest size in bytes)
PRIMITIVES = {
    "byte": ("WriteByte({0})", "reader.ReadByte()", 1),
    "bool": ("WriteBool({0})", "reader.ReadBool()", 1),
    "ushort": ("WriteUInt16({0})", "reader.ReadUInt16()", 2),
    "int": ("WriteInt32({0})", "reader.ReadInt32()", 4),
    "uint": ("WriteUInt32({0})", "reader.ReadUInt32()", 4),
    "long": ("WriteInt64({0})", "reader.ReadInt64()", 8),
    "ulong": ("WriteUInt64({0})", "reader.ReadUInt64()", 8),
    "double": ("WriteDouble({0})", "reader.ReadDouble()", 8),
    "string": ("WriteString({0})", "reader.ReadString()", 4),
    "byte[]": ("WriteBytes({0})", "reader.ReadBytes().ToArray()", 4),
    "string[]": ("WriteStrings({0})", "reader.ReadStrings()", 4),
    "int[]": ("WriteInt32s({0})", "reader.ReadInt32s()", 4),
}

ENUMS = {
    "RegistrationKind": "byte",
    "InvokeKind": "byte",
    "CallKind": "ushort",
    "CallStatus": "byte",
    "HookStatus": "byte",
    "PluginLogLevel": "byte",
    "ColumnType": "byte",
    "TableOp": "byte",
    "WiredBoxKind": "byte",
    "WiredEditorWay": "byte",
    "WiredFieldKind": "byte",
    "WiredActionKind": "byte",
    "FurniHookStep": "byte",
}

# Enum fields that carry a set of flags: (shape, field) and the comment above their read call.
FLAGS = {
    ("FurniInteractionSpec", "Steps"): "A set of flags, so Known would refuse it. The registration refuses unknown steps with a reason.",
}


def main():
    names = {shape[0] for shape in SHAPES}
    sizes = {}

    def smallest(type_):
        if type_ in PRIMITIVES:
            return PRIMITIVES[type_][2]
        if type_ in ENUMS:
            return PRIMITIVES[ENUMS[type_]][2]
        if type_.endswith("[]"):
            return 4
        return sizes[type_]

    out = [
        "// Written by tools/plugin-protocol/messages.py. Change the table there, not this file.",
        "namespace Plus.Plugin.Protocol;",
        "",
    ]

    for name, kind, fields in SHAPES:
        parsed = [field.split()[:2] for field in fields.split(",")]
        sizes[name] = sum(smallest(type_) for type_, _ in parsed)
        writes, reads = [], []

        for type_, field in parsed:
            if type_ in PRIMITIVES:
                writes.append("writer." + PRIMITIVES[type_][0].format(field) + ";")
                reads.append(PRIMITIVES[type_][1])
            elif type_ in ENUMS:
                base = ENUMS[type_]
                writes.append("writer." + PRIMITIVES[base][0].format(f"({base}){field}") + ";")
                read = f"({type_}){PRIMITIVES[base][1]}"
                comment = FLAGS.get((name, field))
                reads.append(f"// {comment}\n            {read}" if comment else f"WireCodec.Known({read})")
            elif type_.endswith("[]") and type_[:-2] in names:
                item = type_[:-2]
                writes.append(f"WireCodec.WriteList(writer, {field});")
                reads.append(f"WireCodec.ReadList<{item}>(ref reader, {sizes[item]})")
            elif type_ in names:
                writes.append(f"{field}.Write(writer);")
                reads.append(f"{type_}.Read(ref reader)")
            else:
                raise SystemExit(f"{name}.{field}: unknown type {type_}")

        interface = f"IWireMessage<{name}>" if kind else f"IWireBody<{name}>"
        out.append(f"internal readonly record struct {name}({fields}) : {interface}")
        out.append("{")

        if kind:
            out.append(f"    public static MessageKind Wire => MessageKind.{kind};")
            out.append("")

        out.append("    public void Write(WireWriter writer)")
        out.append("    {")
        out += ["        " + write for write in writes]
        out.append("    }")
        out.append("")

        if len(reads) == 1:
            out.append(f"    public static {name} Read(ref WireReader reader) => new({reads[0]});")
        else:
            out.append(f"    public static {name} Read(ref WireReader reader) =>")
            out.append("        new(" + ",\n            ".join(reads) + ");")

        out.append("}")
        out.append("")

    Path("Plus.Plugin.Protocol/Messages.cs").write_text("\n".join(out).rstrip("\n") + "\n")


if __name__ == "__main__":
    main()
