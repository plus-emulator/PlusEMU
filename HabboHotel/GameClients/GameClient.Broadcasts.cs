using Plus.Communication.Packets;
using Plus.Communication.Revisions;

namespace Plus.HabboHotel.GameClients;

public abstract partial class GameClient
{
    // Composers can reference mutable room state. Reuse an encoding only within this broadcast.
    internal static void SendBroadcast(IServerPacket composer, IEnumerable<GameClient> clients, Func<GameClient, bool>? canSend = null)
    {
        (Revision, IPacketFactory, Type, uint) firstKey = default;
        byte[]? first = null;
        Dictionary<(Revision, IPacketFactory, Type, uint), byte[]>? others = null;

        foreach (var client in clients) {
            // Skip clients that have not finished choosing a revision.
            if (client.Revision is not { } revision || composer is Plus.Communication.Packets.Outgoing.IClientExtensionPacket && client.SkipsClientExtensions) {
                continue;
            }

            var outgoingMessageId = revision.InternalIdToOutgoingIdMapping[composer.MessageId];
            var key = (revision, client._packetFactory, client.GetType(), outgoingMessageId);

            byte[] buffer;

            if (first == null) {
                firstKey = key;
                first = buffer = client.EncodePacket(composer, outgoingMessageId);
            }
            else if (key.Equals(firstKey)) {
                buffer = first;
            }
            else {
                others ??= new();

                if (!others.TryGetValue(key, out var alternate)) {
                    alternate = client.EncodePacket(composer, outgoingMessageId);
                    others.Add(key, alternate);
                }

                buffer = alternate;
            }

            client.SendEncoded(buffer, canSend, broadcast: true);
            client.LogPacket(composer, outgoingMessageId);
        }
    }

    // A rider and its horse must arrive in one message even when the first write is slow.
    internal static void SendBroadcast(IReadOnlyList<IServerPacket> composers, IEnumerable<GameClient> clients)
    {
        var buffers = new List<(IServerPacket Composer, uint MessageId, byte[] Buffer)>(composers.Count);

        foreach (var client in clients) {
            if (client.Revision is not { } revision) {
                continue;
            }

            buffers.Clear();
            var length = 0;

            foreach (var composer in composers) {
                if (composer is Plus.Communication.Packets.Outgoing.IClientExtensionPacket && client.SkipsClientExtensions) {
                    continue;
                }

                var outgoingMessageId = revision.InternalIdToOutgoingIdMapping[composer.MessageId];
                var frame = client.EncodePacket(composer, outgoingMessageId);
                length = checked(length + frame.Length);
                buffers.Add((composer, outgoingMessageId, frame));
            }

            if (buffers.Count == 0) {
                continue;
            }

            var payload = buffers[0].Buffer;

            if (buffers.Count > 1) {
                payload = GC.AllocateUninitializedArray<byte>(length);
                var offset = 0;

                foreach (var entry in buffers) {
                    entry.Buffer.CopyTo(payload, offset);
                    offset += entry.Buffer.Length;
                }
            }

            client.SendEncoded(payload);

            foreach (var entry in buffers) {
                client.LogPacket(entry.Composer, entry.MessageId);
            }
        }
    }
}
