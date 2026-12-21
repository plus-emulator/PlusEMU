using Plus.HabboHotel.GameClients;

namespace Plus.HabboHotel.Rooms.Instance;

/// <summary>The cinematic camera control of each user, the open cinematic speech cards and the skip and completion answers.</summary>
public partial class WiredComponent
{
    internal bool IsCameraControlled(RoomUser user) => throw new NotImplementedException();

    internal int OpenCinematicSpeeches(RoomUser user) => throw new NotImplementedException();

    internal void SkipCinematicCamera(GameClient session) => throw new NotImplementedException();

    internal void CompleteCinematicSpeech(GameClient session, uint roomId, int speechId, int reason) => throw new NotImplementedException();
}
