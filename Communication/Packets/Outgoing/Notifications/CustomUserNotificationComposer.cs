using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Packets.Outgoing.Notifications;

/// <summary>The windows the client can open by their code.</summary>
public enum CustomUserNotification
{
    CostumeNeeded = 1,
    ClubNeededForHopper = 2,
    ClubNeededForGate = 3,
    RespectOffStage = 4,
    RespectWithoutAudience = 5,
}

public sealed class CustomUserNotificationComposer(CustomUserNotification code) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.CustomUserNotificationComposer;

    public void Compose(IOutgoingPacket packet) => packet.WriteInteger((int)code);
}
