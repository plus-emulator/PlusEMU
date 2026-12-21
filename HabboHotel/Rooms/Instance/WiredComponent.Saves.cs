using Plus.Communication.Packets.Outgoing.Handshake;
using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Rooms.Instance;

/// <summary>The answer to a refused Wired save.</summary>
public partial class WiredComponent
{
    /// <summary>The number Habbo sends in the error report of a refused save.</summary>
    internal const int RefusedSaveCode = 3051;

    internal void ReportRefusedSave(GameClient session) => session.Send(new ErrorReportComposer(RefusedSaveCode, 1, _clock.GetUtcNow()));
}
