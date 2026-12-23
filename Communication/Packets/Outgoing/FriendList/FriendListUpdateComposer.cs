using System.Collections.Immutable;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Messenger;

namespace Plus.Communication.Packets.Outgoing.FriendList;

public class FriendListUpdateComposer : IServerPacket
{
    private readonly ImmutableArray<MessengerBuddyModification> _modifications;
    private readonly MessengerCategories _categories;

    public uint MessageId => ServerPacketHeader.FriendListUpdateComposer;

    public FriendListUpdateComposer(IReadOnlyList<MessengerBuddyModification> modifications, MessengerCategories? categories = null)
    {
        _modifications = modifications.ToImmutableArray();
        _categories = categories ?? MessengerCategories.None;
    }

    public void Compose(IOutgoingPacket packet)
    {
        MessengerCategoryWire.Write(packet, _categories);
        packet.WriteInteger(_modifications.Length);

        foreach (var modification in _modifications) {
            packet.WriteInteger((int)modification.Type);

            if (modification.Type == BuddyModificationType.Added || modification.Type == BuddyModificationType.Updated) {
                MessengerBuddyWire.Write(packet, modification.Buddy!);
            }
            else {
                packet.WriteInteger(modification.BuddyId);
            }
        }
    }
}
