using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Users.Newcomers.Gifts;

namespace Plus.Communication.Packets.Outgoing.Newcomers;

/// <summary>The gifts a new player can pick. An empty text key makes the client use the name of the product.</summary>
public sealed class NewUserExperienceGiftOfferComposer(IReadOnlyList<NewcomerGiftStep> steps) : IServerPacket
{
    public uint MessageId => ServerPacketHeader.NewUserExperienceGiftOfferComposer;

    public void Compose(IOutgoingPacket packet)
    {
        packet.WriteInteger(steps.Count);

        foreach (var step in steps) {
            packet.WriteInteger(step.Day);
            packet.WriteInteger(step.Step);
            packet.WriteInteger(step.Gifts.Count);

            foreach (var gift in step.Gifts) {
                packet.WriteString(gift.Picture);
                packet.WriteInteger(gift.Products.Count);

                foreach (var product in gift.Products) {
                    packet.WriteString(product.ProductCode);
                    packet.WriteString(product.TextKey);
                }
            }
        }
    }
}
