using Plus.Utilities;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Plus.HabboHotel.Users.Blocks;

namespace Plus.HabboHotel.Rooms;

public sealed record RoomUserStatusSnapshot(int VirtualId, int X, int Y, string Z, int HeadRotation,
    int BodyRotation, string Status, int RoomGroupRole = 0)
{
    public static ImmutableArray<RoomUserStatusSnapshot> Capture(IEnumerable<RoomUser> users) =>
        users.Select(user => Capture(user)).ToImmutableArray();

    /// <summary>The statuses as this viewer sees them: a sign of a user whose actions are hidden is left out.</summary>
    internal static ImmutableArray<RoomUserStatusSnapshot> Capture(IEnumerable<RoomUser> users, RoomUser viewer) =>
        users.Select(user => Capture(user, showSign: !BlockPolicy.HidesActions(user, viewer))).ToImmutableArray();

    internal static RoomUserStatusSnapshot Capture(RoomUser user, string? gesture = null, bool showSign = true)
    {
        var statusText = new StringBuilder("/");

        foreach (var status in user.Statusses.ToList()) {
            if (!showSign && status.Key == "sign") {
                continue;
            }

            statusText.Append(status.Key);

            if (!string.IsNullOrEmpty(status.Value)) {
                statusText.Append(' ').Append(status.Value);
            }

            statusText.Append('/');
        }

        if (gesture != null) {
            statusText.Append("gst ").Append(gesture).Append('/');
        }

        statusText.Append('/');

        return new(user.VirtualId, user.X, user.Y, TextHandling.GetString(user.Z),
            user.RotHead, user.RotBody, statusText.ToString(), user.IsBot ? 0 : user.AttachedRoom?.Group?.RoomRole(user.HabboId) ?? 0);
    }
}
