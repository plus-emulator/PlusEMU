using System.Buffers.Binary;
using System.Text.Unicode;
using Microsoft.IO;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Flash;

public class FlashOutgoingPacket : IOutgoingPacket
{
    private readonly RecyclableMemoryStream _stream;

    public FlashOutgoingPacket(RecyclableMemoryStream stream)
    {
        _stream = stream;
        _stream.Advance(6);
    }

    public ReadOnlyMemory<byte> Buffer => _stream.GetMemory();
    public void WriteByte(byte value) => _stream.WriteByte(value);

    public void WriteShort(short value)
    {
        BinaryPrimitives.WriteInt16BigEndian(_stream.GetSpan(sizeof(short)), value);
        _stream.Advance(sizeof(short));
    }

    public void WriteInt(int value)
    {
        BinaryPrimitives.WriteInt32BigEndian(_stream.GetSpan(sizeof(int)), value);
        _stream.Advance(sizeof(int));
    }

    public void WriteUInt(uint value) => WriteInt(unchecked((int)value));

    public void WriteInteger(int value) => WriteInt(value);
    public void WriteUInteger(uint value) => WriteUInt(value);

    public void WriteBool(bool value) => WriteByte(value ? (byte)1 : (byte)0);
    public void WriteBoolean(bool value) => WriteBool(value);

    public void WriteString(string value)
    {
        var text = value.AsSpan();
        // A UTF-16 code unit needs at most three bytes. Stop at a character boundary within the wire limit.
        var capacity = text.Length <= ushort.MaxValue / 3 ? text.Length * 3 : ushort.MaxValue;
        var field = _stream.GetSpan(sizeof(ushort) + capacity);
        Utf8.FromUtf16(text, field.Slice(sizeof(ushort), capacity), out _, out var length);
        BinaryPrimitives.WriteUInt16BigEndian(field, (ushort)length);
        _stream.Advance(sizeof(ushort) + length);
    }

    public void WriteBytes(ReadOnlySpan<byte> value) => _stream.Write(value);

    public void WriteDouble(double value)
    {
        BinaryPrimitives.WriteDoubleBigEndian(_stream.GetSpan(sizeof(double)), value);
        _stream.Advance(sizeof(double));
    }
}
