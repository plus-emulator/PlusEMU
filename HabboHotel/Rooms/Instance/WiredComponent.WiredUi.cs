using System.Buffers.Binary;
using System.Collections.Immutable;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.Communication.Packets.Outgoing.Rooms.Furni.Wired;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items;
using Plus.HabboHotel.Items.Wired;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Ui;

namespace Plus.HabboHotel.Rooms.Instance;

/// <summary>The room's UI furni windows and the windows each user has open.</summary>
public partial class WiredComponent
{
    private IWiredUiWindowStore? _uiStore;
    private readonly WiredUiRoom _ui = new();

    /// <summary>The saved windows of the UI furni; tests replace the database store.</summary>
    public IWiredUiWindowStore UiWindowStore
    {
        get => _uiStore ??= new DatabaseWiredUiWindowStore(_database);
        set => _uiStore = value;
    }

    /// <summary>A user with wired rights used a UI furni: the client opens its editor and asks for the window.</summary>
    internal void OpenUiEditor(GameClient session, Item item)
    {
        if (Settings.CanModify(session) && UiFurni(item.Id) != null) {
            session.Send(new WiredUiOpenConfigurationComposer(item.Id));
        }
    }

    internal void SendUiEditor(GameClient session, uint furniId) => _engine.Mutate(() =>
    {
        if (!Settings.CanModify(session) || UiFurni(furniId) is not { } item || UiWindow(item) is not { } window) {
            return false;
        }

        session.Send(new WiredUiConfigurationComposer(window));

        return true;
    });

    /// <summary>
    /// A save of a UI furni editor. A block that does not fit the furni's own layout gets no answer. A saved window is stored with its
    /// texts through <paramref name="filter"/>, and the editor gets an object data update before its result.
    /// </summary>
    internal void SaveUiWindow(GameClient session, IIncomingPacket packet, Func<string, string> filter) => _engine.Mutate(() =>
    {
        if (packet.Buffer.Length < sizeof(uint)) {
            return false;
        }

        var furniId = BuildersClubItemIds.FromWire(BinaryPrimitives.ReadUInt32BigEndian(packet.Buffer.Span));
        var item = UiFurni(furniId);
        var result = WiredUiRules.Admission(ReferenceEquals(session.GetHabbo()?.CurrentRoom, _room) && Settings.CanModify(session), item != null);

        if (result == null) {
            var layout = WiredUiRules.TypeOf(item!.Definition.ItemName)!.Value;

            if (!WiredUiWindowCodec.TryRead(packet, layout, out var sentType, out var window)) {
                return false;
            }

            result = WiredUiRules.Check(layout, sentType, window);

            if (result == WiredUiSaveResult.Ok) {
                var saved = WiredUiRules.Stored(window, filter);
                UiWindowStore.Save(saved, item.Definition.ItemName);
                _ui.Remember(saved);
                session.Send(new ObjectDataUpdateComposer(furniId, ""));
            }
        }

        session.Send(new WiredUiUpdateResultComposer(furniId, result.Value));

        return true;
    });

    /// <summary>
    /// The key a save of a UI box is refused with, or null. Every picked furni must be a UI furni, and UI Input must list inputs of the
    /// room's UI furni.
    /// </summary>
    internal string? UiSaveRefusal(string name, WiredNativeEditorConfiguration native)
    {
        if (!WiredUiRules.UiBoxes.Contains(name)) {
            return null;
        }

        string? refusal = null;
        _engine.Mutate(() =>
        {
            if ((native.FurniSourceTypes.IsDefaultOrEmpty || native.FurniSourceTypes[0] == WiredSources.Selected)
                && native.PrimaryItems.Any(pick => _room.GetRoomItemHandler()?.GetItem(pick.ItemId) is { } picked && UiFurni(picked.Id) == null)) {
                refusal = WiredUiRules.RequireUiFurniture;
            }
            else if (name == WiredUiRules.InputTrigger && !WiredUiRules.ValidTriggerInputs(native.Text, RoomUiInputs())) {
                refusal = WiredUiRules.InputsInvalid;
            }

            return true;
        });

        return refusal;
    }

    /// <summary>Editor context 10 of UI Input: every input of the room's UI furni.</summary>
    internal ImmutableArray<string> UiInputOptions()
    {
        var inputs = ImmutableArray<string>.Empty;
        _engine.Mutate(() =>
        {
            inputs = RoomUiInputs();

            return true;
        });

        return inputs;
    }

    private ImmutableArray<string> RoomUiInputs() => WiredUiRules.RoomInputs(UiFurniInRoom().Select(UiWindow).OfType<WiredUiWindow>());

    private IEnumerable<Item> UiFurniInRoom() => _room.GetRoomItemHandler()?.GetFloor.Where(item => !item.IsTemporary && WiredUiRules.IsUiFurni(item)) ?? [];

    private Item? UiFurni(uint furniId) => _room.GetRoomItemHandler()?.GetItem(furniId) is { IsTemporary: false } item && WiredUiRules.IsUiFurni(item) ? item : null;

    private WiredUiWindow? UiWindow(Item item) => _ui.Window(item.Id) ?? _ui.Load(item, UiWindowStore);

    private void UiFurniAttached(Item item)
    {
        if (!item.IsTemporary && WiredUiRules.IsUiFurni(item) && ReferenceEquals(_room.GetRoomItemHandler()?.GetItem(item.Id), item)) {
            _ui.Load(item, UiWindowStore);
        }
    }
}
