using System.Collections.Immutable;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing.WiredVariables;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.PathFinding;

namespace Plus.HabboHotel.Items.Wired.Variables;

public interface IWiredVariableMenuService
{
    void ShowCatalogHash(Room room, GameClient session);
    void ShowCatalogDiff(Room room, GameClient session, IReadOnlyDictionary<string, int> known);
    void ShowSnapshot(Room room, GameClient session);
    void ShowHolders(Room room, GameClient session, string id);
    void ShowHolderPage(Room room, GameClient session, string id, int page, int size, int sort, int userType);
    void Write(Room room, GameClient session, WiredVariableMenuWrite request);
    void Manage(Room room, GameClient session, WiredVariableMenuWrite request);
    void ShowExactSnapshot(Room room, GameClient session);
    void ShowExactHolders(Room room, GameClient session, string id);
    void ShowExactHolderPage(Room room, GameClient session, string id, int page, int size, int sort, int userType);
    void WriteExact(Room room, GameClient session, WiredVariableMenuWrite request);
    void ManageExact(Room room, GameClient session, WiredVariableMenuWrite request);
    void WriteObject(Room room, GameClient session, WiredObjectVariableWrite request);
    void ReadObject(Room room, GameClient session, int type, int objectId);
}

/// <summary>Editor catalog, holder and write orchestration; owns the inspect and modify rights and every response it sends.</summary>
public sealed class WiredVariableMenuService : IWiredVariableMenuService
{
    public void ShowCatalogHash(Room room, GameClient session)
    {
        try {
            if (!CanSendCatalog(room, session) || !room.GetWired().Variables.TryCaptureNativeCatalog(out var catalog)) {
                return;
            }

            if (CanSendCatalog(room, session)) {
                session.Send(new WiredAllVariablesHashComposer(catalog!.Hash));
            }
        }
        catch (Exception) { }
    }

    public void ShowCatalogDiff(Room room, GameClient session, IReadOnlyDictionary<string, int> known)
    {
        try {
            if (!CanSendCatalog(room, session) || !room.GetWired().Variables.TryCaptureNativeCatalog(out var catalog)) {
                return;
            }

            foreach (var diff in catalog!.Diff(known)) {
                if (!CanSendCatalog(room, session)) {
                    return;
                }

                session.Send(new WiredNativeCatalogDiffComposer(diff));
            }
        }
        catch (Exception) { }
    }

    // Permission precedes current-room proof on each send; neither is held across transport callbacks.
    private static bool CanSendCatalog(Room room, GameClient session) => room.GetWired().Settings.CanInspect(session)
        && ReferenceEquals(session.GetHabbo().CurrentRoom, room);

    public void ShowSnapshot(Room room, GameClient session) => ShowSnapshot(room, session, false);
    public void ShowExactSnapshot(Room room, GameClient session) => ShowSnapshot(room, session, true);
    public void ShowHolders(Room room, GameClient session, string id) => ShowHolders(room, session, id, false);
    public void ShowExactHolders(Room room, GameClient session, string id) => ShowHolders(room, session, id, true);
    public void ShowHolderPage(Room room, GameClient session, string id, int page, int size, int sort, int userType) =>
        ShowHolderPage(room, session, id, page, size, sort, userType, false);
    public void ShowExactHolderPage(Room room, GameClient session, string id, int page, int size, int sort, int userType) =>
        ShowHolderPage(room, session, id, page, size, sort, userType, true);
    public void Write(Room room, GameClient session, WiredVariableMenuWrite request) => Write(room, session, request, false);
    public void WriteExact(Room room, GameClient session, WiredVariableMenuWrite request) => Write(room, session, request, true);
    public void Manage(Room room, GameClient session, WiredVariableMenuWrite request) => Manage(room, session, request, false);
    public void ManageExact(Room room, GameClient session, WiredVariableMenuWrite request) => Manage(room, session, request, true);

    private static void ShowSnapshot(Room room, GameClient session, bool exact)
    {
        if (!CanInspect(room, session)) {
            return;
        }

        SendSnapshot(room, session, Menu(room).Snapshot(), exact);
    }

    private static void ShowHolders(Room room, GameClient session, string id, bool exact)
    {
        if (!CanInspect(room, session)) {
            return;
        }

        var menu = Menu(room);

        if (menu.Catalog().Find(id) is { } variable) {
            variable = WiredVariableWireCapture.Capture(variable);
            var holders = menu.Live(variable).ToImmutableArray();
            SendFrozen(room, session, holders, exact, () => new WiredVariableHoldersComposer(room.Id, variable, holders, exact));
        }
    }

    private static void ShowHolderPage(Room room, GameClient session, string id, int page, int size, int sort, int userType, bool exact)
    {
        if (!CanInspect(room, session)) {
            return;
        }

        var menu = Menu(room);

        if (menu.Catalog().Find(id) is { } variable) {
            var result = menu.Page(variable, page, size, sort, userType);
            result = result with { Holders = result.Holders.ToImmutableArray() };
            SendFrozen(room, session, result.Holders, exact, () => new WiredVariableHoldersPageComposer(id, result, userType, sort, exact));
        }
    }

    private static void Write(Room room, GameClient session, WiredVariableMenuWrite request, bool exact)
    {
        if (!ReferenceEquals(session.GetHabbo().CurrentRoom, room) || !room.GetWired().Settings.CanModify(session)) {
            session.SendNotification("You do not have permission to change variables.");
            ShowSnapshot(room, session, exact);

            return;
        }

        var menu = Menu(room);

        if (!AsRoomTick(room, () => menu.Write(request.Target, request.TargetId, request.DefinitionId, request.Value, WiredVariableMutation.Set, request.Token))) {
            session.SendNotification("The variable value could not be changed.");
        }

        SendSnapshot(room, session, menu.Snapshot(), exact);
    }

    /// <summary>
    /// The AIR inspection tab's edit. It sends no reply: the change reaches the room through the holder's own updates and the tab re-reads
    /// the object. A request without modify rights, or naming a variable of another target, does nothing.
    /// </summary>
    public void WriteObject(Room room, GameClient session, WiredObjectVariableWrite request)
    {
        if (!ReferenceEquals(session.GetHabbo().CurrentRoom, room) || !room.GetWired().Settings.CanModify(session)
            || !Configuration.WiredNativeAuxiliaryEditor.TryTarget(request.Target, out var scalar)
            || !WiredVariableDescription.TryParseCatalogId(request.VariableId, out var target, out var token) || (int)target != scalar
            || target is not (WiredVariableTarget.User or WiredVariableTarget.Furni or WiredVariableTarget.Global)) {
            return;
        }

        var targetId = request.ObjectId;

        if (target == WiredVariableTarget.User) {
            if (room.GetRoomUserManager().GetRoomUserByVirtualId(request.ObjectId) is not { } user) {
                return;
            }

            targetId = WiredVariableMenu.MenuEntityId(user);
        }

        var mutation = request.Operation switch
        {
            0 => WiredVariableMutation.Set,
            1 => WiredVariableMutation.Replace,
            _ => WiredVariableMutation.Remove
        };
        uint definitionId = 0;
        var custom = token.StartsWith("custom:", StringComparison.Ordinal) && WiredVariableModule.TryDefinitionId(token, out definitionId);

        AsRoomTick(room, () => Menu(room).Write(target, targetId, custom ? definitionId : 0, request.Value, mutation, custom ? "" : token));
    }

    /// <summary>
    /// The AIR inspection tab's read of one object: a furni (0, item id), a user (1, room index) or the room (-10). Answered with every
    /// variable value the object holds, by catalogue id. Nothing is sent without inspect rights or for an unknown object.
    /// </summary>
    public void ReadObject(Room room, GameClient session, int type, int objectId)
    {
        objectId = type == 0 ? BuildersClubItemIds.FromWire(objectId) : objectId;

        if (!CanInspect(room, session) || Menu(room).ReadObject(type, objectId) is not { } result) {
            return;
        }

        session.Send(new Plus.Communication.Packets.Outgoing.WiredVariables.WiredVariablesForObjectComposer(type, objectId, result.Values,
            result.ConfiguredIn));
    }

    // Clearing can reach offline holders and needs manage rights as well as modify rights.
    private static void Manage(Room room, GameClient session, WiredVariableMenuWrite request, bool exact)
    {
        var settings = room.GetWired().Settings;

        if (!ReferenceEquals(session.GetHabbo().CurrentRoom, room) || !settings.CanModify(session)) {
            session.SendNotification("You do not have permission to change variables.");
            ShowSnapshot(room, session, exact);

            return;
        }

        var menu = Menu(room);

        if (request.Action == 2) {
            if (settings.CanManage(session)) {
                menu.Clear(request.Target, request.DefinitionId);
            }
            else {
                session.SendNotification("You do not have permission to clear variable holders.");
            }
        }
        else if (!AsRoomTick(room, () => menu.Write(request.Target, request.TargetId, request.DefinitionId, request.Value,
            request.Action == 1 ? WiredVariableMutation.Remove : WiredVariableMutation.Replace))) {
            session.SendNotification("The variable value could not be changed.");
        }

        SendSnapshot(room, session, menu.Snapshot(), exact);
    }

    // A write that moves a furni carries the users on it at once, as in a room tick, instead of on the next tick.
    private static bool AsRoomTick(Room room, Func<bool> write)
    {
        lock (room.NavigationSync) {
            using var owner = RoomOwnerScope.Enter(room);

            return write();
        }
    }

    private static void SendSnapshot(Room room, GameClient session, WiredVariableMenuSnapshot snapshot, bool exact)
    {
        snapshot = snapshot with
        {
            Definitions = snapshot.Definitions.Select(WiredVariableWireCapture.Capture).ToImmutableArray(),
            Assignments = snapshot.Assignments.ToImmutableArray()
        };
        SendFrozen(room, session, snapshot.Assignments, exact, () => new WiredUserVariablesDataComposer(snapshot, exact));
    }

    // Preflight and compose the same immutable values; recheck captured room and current rights at the send boundary.
    private static void SendFrozen(Room room, GameClient session, IReadOnlyList<WiredVariableStoredHolder> values,
        bool exact, Func<IServerPacket> compose)
    {
        if (!CanInspect(room, session)) {
            return;
        }

        if (!WiredVariableWireProtocol.CanSend(values, exact)) {
            if (CanInspect(room, session)) {
                session.SendNotification("This variable contains a 64-bit value. Use the exact variable endpoint to inspect it.");
            }

            return;
        }

        var packet = compose();

        if (CanInspect(room, session)) {
            session.Send(packet);
        }
    }

    private static bool CanInspect(Room room, GameClient session) =>
        ReferenceEquals(session.GetHabbo().CurrentRoom, room) && room.GetWired().Settings.CanInspect(session);
    private static WiredVariableMenu Menu(Room room) => new(room, room.GetWired().Variables);
}
