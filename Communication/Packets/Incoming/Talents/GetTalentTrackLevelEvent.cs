using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Talents;

namespace Plus.Communication.Packets.Incoming.Talents;

/// <summary>Asks for the level on a talent track.</summary>
internal sealed class GetTalentTrackLevelEvent(ITalentTrackPresentationService presentation) : IPacketEvent
{
    public Task Parse(GameClient session, IIncomingPacket packet)
    {
        presentation.ShowLevel(session, packet.ReadString());

        return Task.CompletedTask;
    }
}
