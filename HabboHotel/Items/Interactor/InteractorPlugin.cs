using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Items.Plugins;
using Plus.HabboHotel.Items.Wired.Plugins;
using Plus.HabboHotel.Rooms;
using Plus.Plugin.Protocol;
using Plus.Plugins;

namespace Plus.HabboHotel.Items.Interactor;

/// <summary>
/// The interaction of a furni that a plugin serves. It asks the plugin only for the steps the plugin implements, and applies the answer.
/// A step that the plugin does not implement, or that comes while the plugin is off, goes to the plain interaction of the furni.
/// A plugin that does not answer in time changes nothing.
/// </summary>
internal sealed class InteractorPlugin(Item item, PluginInteraction interaction, IFurniInteractor plain) : IFurniInteractor
{
    public PluginInteraction Interaction => interaction;

    public void OnPlace(GameClient? session, Item placed)
    {
        // A move by a player also places the furni again. The plugin hears of it as a move.
        if (placed.Moving || session?.GetHabbo() is not { } habbo || !Ask(FurniHookStep.Place, null, habbo.Id)) {
            plain.OnPlace(session, placed);
        }
    }

    public void OnMove(GameClient? session, Item moved, int fromX, int fromY, int fromRotation)
    {
        if (session?.GetHabbo() is not { } habbo || !Ask(FurniHookStep.Move, null, habbo.Id, fromX: fromX, fromY: fromY, fromRotation: fromRotation)) {
            plain.OnMove(session, moved, fromX, fromY, fromRotation);
        }
    }

    public void OnRemove(GameClient? session, Item removed) => plain.OnRemove(session, removed);

    public void OnTrigger(GameClient? session, Item used, int request, bool hasRights)
    {
        var avatar = session?.GetHabbo() is { } habbo ? item.GetRoom()?.GetRoomUserManager().GetRoomUserByHabbo(habbo.Id) : null;

        if (avatar == null || !Ask(FurniHookStep.Use, avatar, avatar.HabboId, request, hasRights)) {
            plain.OnTrigger(session, used, request, hasRights);
        }
    }

    public void OnWiredTrigger(Item triggered) => plain.OnWiredTrigger(triggered);

    public void OnWalkOn(RoomUser user)
    {
        if (!Ask(FurniHookStep.WalkOn, user, user.IsBot ? 0 : user.HabboId)) {
            plain.OnWalkOn(user);
        }
    }

    public void OnWalkOff(RoomUser user)
    {
        if (!Ask(FurniHookStep.WalkOff, user, user.IsBot ? 0 : user.HabboId)) {
            plain.OnWalkOff(user);
        }
    }

    /// <summary>False when the step goes to the plain interaction: the plugin does not implement it, or it is not running.</summary>
    private bool Ask(FurniHookStep step, RoomUser? avatar, int playerId, int request = 0, bool hasRights = false, int fromX = 0, int fromY = 0, int fromRotation = 0)
    {
        if (!interaction.Steps.HasFlag(step) || item.Id > int.MaxValue || item.GetRoom() is not { } room || room.GetWired()?.PluginGate is not { } gate) {
            return false;
        }

        var question = new FurniHookRequest(step, (int)room.Id, GamePlugins.Furni(item), avatar == null ? [] : [WiredPluginBox.Avatar(avatar)], playerId, request, hasRights,
            fromX, fromY, fromRotation);

        switch (gate.Ask(room, interaction, question, out var answer)) {
            case PluginHookOutcome.NotRunning:
                return false;
            case PluginHookOutcome.Answered:
                PluginFurniActions.Apply(room, interaction, answer.Actions ?? []);
                break;
        }

        return true;
    }
}
