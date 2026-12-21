using System.Collections.Immutable;
using Plus.HabboHotel.Items.Wired.Configuration;
using Plus.HabboHotel.Items.Wired.Runtime;
using Plus.HabboHotel.Items.Wired.Variables;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Instance;

namespace Plus.HabboHotel.Items.Wired.Cinematic;

/// <summary>
/// The cinematic effects and Play Trax Sound. A camera operation goes only to the affected users. Move,
/// follow, zoom, shake, speech, close speech, walk to furni and the Dizzy, Blind and Blur camera effects need the user's camera
/// under Wired control; other operations do not. Move, follow, zoom and those three camera effects log a camera error for each user
/// without control; the others skip that user without a log.
/// </summary>
internal static class WiredCinematicActions
{
    public const int StopCode = 70;
    private const int ShakeCode = 71, MoveCode = 72, FollowCode = 73, ZoomCode = 74, FxCode = 75, ControlCode = 76, DarknessCode = 79,
        CloseSpeechCode = 86;

    private static int P(WiredConfiguration config, int index) => config.IntParams.Length > index ? config.IntParams[index] : 0;

    public static bool Execute(string name, WiredRuntimeContext context, WiredConfiguration config, Func<string, Item[]> furni,
        Func<string, RoomUser[]> users)
    {
        var wired = context.Room.GetWired();
        var p = config.IntParams;

        switch (name) {
            case WiredCinematicRules.ControlCamera:
                return Send(context, users("viewers"), ControlCode, p,
                    viewer => wired.ControlCamera(viewer, new(p[4], p[6] == 1, p[1] == 1, p[0] == 1, p[5] == 1)));
            case WiredCinematicRules.StopCamera:
                return Send(context, users("viewers"), StopCode, p, wired.ReleaseCamera);
            case WiredCinematicRules.CameraShake:
                return SendControlled(context, users("viewers"), new(ShakeCode, p), false);
            case WiredCinematicRules.ZoomCamera:
                return SendControlled(context, users("viewers"), new(ZoomCode, p), true);
            case WiredCinematicRules.CameraFx:
                return p[0] is 2 or 3 or 9 ? SendControlled(context, users("viewers"), new(FxCode, p), true) : Send(context, users("viewers"), FxCode, p);
            case WiredCinematicRules.MoveCamera:
                return Target(p[2] == 1, furni, users) is { } target
                    && SendControlled(context, users("viewers"), new(MoveCode, [p[0], p[1], target.X, target.Y, target.Z, target.Category, target.Id]), true);
            case WiredCinematicRules.FollowObject:
                return Target(p[0] == 1, furni, users) is { } followed
                    && SendControlled(context, users("viewers"), new(FollowCode, [followed.Category, followed.Id]), true);
            case WiredCinematicRules.Darkness:
                return Darkness(context, config, furni, users);
            case WiredCinematicRules.Speech:
                return Speech(context, config, furni, users);
            case WiredCinematicRules.CloseSpeech:
                return CloseSpeech(context, config, furni, users);
            case WiredCinematicRules.UserWalkToFurni:
                return WalkToFurni(context, furni("target"), users("users"));
            case WiredCinematicRules.PlayTraxSound:
                return PlayTrax(context, config, furni, users);
            default:
                throw new InvalidOperationException("Action has no executor.");
        }
    }

    private static bool Send(WiredRuntimeContext context, IEnumerable<RoomUser> viewers, int code, ImmutableArray<int> values,
        Action<RoomUser>? apply = null)
    {
        var sent = false;

        foreach (var viewer in viewers.Where(user => !user.IsBot)) {
            apply?.Invoke(viewer);
            context.Room.GetWired().SendCinematic(context, viewer, new(code, values));
            sent = true;
        }

        return sent;
    }

    private static bool SendControlled(WiredRuntimeContext context, IEnumerable<RoomUser> viewers, CinematicWiredOperation operation, bool logged)
    {
        var wired = context.Room.GetWired();
        var humans = viewers.Where(user => !user.IsBot).ToArray();

        if (logged) {
            foreach (var _ in humans.Where(user => !wired.IsCameraControlled(user))) {
                wired.RecordError(WiredErrorKind.CameraNotControlled);
            }
        }

        return Send(context, humans.Where(wired.IsCameraControlled), operation.Code, operation.Params);
    }

    private readonly record struct CinematicObject(int Category, int Id, int X, int Y, int Z)
    {
        public (int, int) Key => (Category, Id);
    }

    // A box with one target and several picks uses the furni with the highest id, or the user with the highest room index.
    private static CinematicObject? Target(bool user, Func<string, Item[]> furni, Func<string, RoomUser[]> users) =>
        user ? users("target").MaxBy(avatar => avatar.VirtualId) is { } avatar ? Of(avatar) : null
            : furni("target").MaxBy(item => item.Id) is { } item ? Of(item) : null;

    private static CinematicObject Of(RoomUser user) =>
        new(WiredCinematicRules.AvatarCategory, user.VirtualId, user.X * 1000, user.Y * 1000, (int)Math.Round(user.Z * 1000));

    private static CinematicObject Of(Item item) =>
        new(item.IsWallItem ? WiredCinematicRules.WallFurniCategory : WiredCinematicRules.FloorFurniCategory, unchecked((int)item.Id),
            item.GetX * 1000, item.GetY * 1000, (int)Math.Round(item.GetZ * 1000));

    // [action, darkness option, number, target, radius option, number, target, shape, edge, transition, spotlight is a user].
    private static bool Darkness(WiredRuntimeContext context, WiredConfiguration config, Func<string, Item[]> furni, Func<string, RoomUser[]> users)
    {
        var p = config.IntParams;
        var amount = Math.Clamp(Amount(context, config, 0, "darkness", p[1], p[2], p[3]), 0, 100);
        var radius = Math.Clamp(Amount(context, config, 1, "radius", p[4], p[5], p[6]), 1, 25);
        var target = p[0] != 0 ? null : Target(p[10] == 1, furni, users);

        return Send(context, users("viewers"), DarknessCode, [p[0], (int)amount, (int)radius, p[7], p[8], p[9], target?.Category ?? 0, target?.Id ?? -1]);
    }

    /// <summary>A literal, or the variable of the slot read on its holder. A variable that cannot be read falls back to the literal.</summary>
    private static long Amount(WiredRuntimeContext context, WiredConfiguration config, int slot, string role, int option, int literal, int target)
    {
        if (option == 0 || config.VariableIds.Length <= slot || WiredVariableAbsent.Is(config.VariableIds[slot])) {
            return literal;
        }

        using var queries = new WiredVariableQueries(context.Room.GetWired().Variables.Module, WiredVariableRuntimeFrames.Create(context, context.VariableFrame));

        return queries.ReadOperand((WiredVariableTarget)target, config.VariableIds[slot], config.UserSources.GetValueOrDefault(role),
            config.FurniSources.GetValueOrDefault(role), config) ?? literal;
    }

    private static CinematicObject[] Speakers(bool user, string role, Func<string, Item[]> furni, Func<string, RoomUser[]> users) =>
        user ? [.. users(role).Select(Of)] : [.. furni(role).Select(Of)];

    // Several speakers of one box open their cards in a random order.
    private static CinematicObject[] Shuffled(CinematicObject[] speakers)
    {
        Random.Shared.Shuffle(speakers);

        return speakers;
    }

    // [speaker is a user, timeout on, timeout ms, reveal, Next on, Next ms, operator, operand option, number, target, right side, mask].
    private static bool Speech(WiredRuntimeContext context, WiredConfiguration config, Func<string, Item[]> furni, Func<string, RoomUser[]> users)
    {
        var wired = context.Room.GetWired();
        var p = config.IntParams;
        var viewers = users("viewers").Where(viewer => !viewer.IsBot && wired.IsCameraControlled(viewer)).ToArray();
        var sent = false;

        if (viewers.Length == 0) {
            return false;
        }

        var change = SpeechChange(context, config);

        // Each card gets its own speech id; a card refused for the card limit uses none and logs an error.
        foreach (var speaker in Shuffled(Speakers(p[0] == 1, "speaker", furni, users))) {
            foreach (var viewer in viewers) {
                if (wired.OpenSpeech(viewer, speaker.Key, change) is not { } speechId) {
                    wired.RecordError(WiredErrorKind.CinematicSpeechLimit);
                    continue;
                }

                wired.SendCinematic(context, viewer, new(CinematicWiredOperation.SpeechCode,
                    [speaker.Category, speaker.Id, p[1] == 1 ? p[2] : 0, p[3], p[4] == 1 ? p[5] : -1, speechId, p[10]], config.Text));
                sent = true;
            }
        }

        return sent;
    }

    // What the cards of one run change when they disappear, or null when they change nothing. The operand is read when the card opens.
    private static CinematicSpeechChange? SpeechChange(WiredRuntimeContext context, WiredConfiguration config)
    {
        var p = config.IntParams;

        if (config.VariableIds.Length == 0 || WiredVariableAbsent.Is(config.VariableIds[0]) || P(config, 11) == 0
            || !WiredVariableArithmetic.IsSupported(P(config, 6))) {
            return null;
        }

        return new(config.VariableIds[0], p[6], Amount(context, config, 1, "operand", p[7], p[8], p[9]), p[11]);
    }

    private static bool CloseSpeech(WiredRuntimeContext context, WiredConfiguration config, Func<string, Item[]> furni, Func<string, RoomUser[]> users)
    {
        var wired = context.Room.GetWired();
        var viewers = users("viewers").Where(viewer => !viewer.IsBot && wired.IsCameraControlled(viewer)).ToArray();
        var sent = false;

        foreach (var speaker in Speakers(P(config, 0) == 1, "target", furni, users)) {
            foreach (var viewer in viewers) {
                wired.CloseSpeech(viewer, speaker.Key);
                wired.SendCinematic(context, viewer, new(CloseSpeechCode, [speaker.Category, speaker.Id]));
                sent = true;
            }
        }

        return sent;
    }

    // Each controlled user walks to the picked floor furni with the highest id. A furni on a tile nobody can stand on is never a target.
    private static bool WalkToFurni(WiredRuntimeContext context, Item[] targets, RoomUser[] walkers)
    {
        var target = targets.Where(item => item.IsFloorItem && context.Room.GetGameMap().SquareIsOpen(item.GetX, item.GetY, false))
            .MaxBy(item => item.Id);
        var wired = context.Room.GetWired();
        var walked = false;

        if (target == null) {
            return false;
        }

        foreach (var user in walkers.Where(wired.IsCameraControlled)) {
            user.MoveTo(target.GetX, target.GetY);
            walked = true;
        }

        return walked;
    }

    // [pack, sample option, sample number, sample target, pack source, audience].
    private static bool PlayTrax(WiredRuntimeContext context, WiredConfiguration config, Func<string, Item[]> furni, Func<string, RoomUser[]> users)
    {
        var p = config.IntParams;
        var pack = p[4] == 1
            ? furni("pack").Select(item => WiredCinematicRules.TraxPackOf(item.Definition.ItemName)).FirstOrDefault(found => found > 0)
            : HasTraxPack(context.Room, p[0]) ? p[0] : 0;
        var sample = WiredCinematicRules.TraxSampleId(pack, (int)Math.Clamp(Amount(context, config, 0, "sample", p[1], p[2], p[3]), 1, 9));

        if (sample == 0) {
            context.Room.GetWired().RecordError(WiredErrorKind.TraxPackNotInRoom);

            return false;
        }

        var listeners = p[5] == 1 ? users("audience") : context.Room.GetRoomUserManager().GetRoomUsers().ToArray();

        foreach (var listener in listeners) {
            context.Room.GetWired().SendTraxSample(context, listener, sample);
        }

        return listeners.Length > 0;
    }

    public static bool HasTraxPack(Room room, int pack) =>
        room.GetRoomItemHandler().GetFloor.Any(item => WiredCinematicRules.TraxPackOf(item.Definition.ItemName) == pack);
}
