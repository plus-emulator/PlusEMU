using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Newcomers;

/// <summary>Opens the gift offer for a player who never had the gifts of the first days.</summary>
public sealed class NewUserExperienceNotCompleteComposer : IServerPacket
{
    public uint MessageId => ServerPacketHeader.NewUserExperienceNotCompleteComposer;

    public void Compose(IOutgoingPacket packet) { }
}
