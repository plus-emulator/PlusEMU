using System.Buffers.Binary;
using System.Text;

namespace Plus.Plugin.Protocol;

/// <summary>A message body that does not follow the wire format.</summary>
internal sealed class WireFormatException : Exception
{
    public WireFormatException(string message) : base(message) { }
}

internal interface IWireBody<TSelf> where TSelf : IWireBody<TSelf>
{
    void Write(WireWriter writer);
    static abstract TSelf Read(ref WireReader reader);
}

internal interface IWireMessage<TSelf> : IWireBody<TSelf> where TSelf : IWireMessage<TSelf>
{
    static abstract MessageKind Wire { get; }
}

/// <summary>Writes little-endian values into a buffer that grows.</summary>
internal sealed class WireWriter
{
    private byte[] _buffer;
    private int _length;

    public WireWriter(int capacity = 256) => _buffer = new byte[capacity];

    public int Length => _length;
    public ReadOnlySpan<byte> Written => _buffer.AsSpan(0, _length);

    public void Reset() => _length = 0;

    public void WriteByte(byte value) => throw new NotImplementedException();
    public void WriteBool(bool value) => throw new NotImplementedException();
    public void WriteUInt16(ushort value) => throw new NotImplementedException();
    public void WriteInt32(int value) => throw new NotImplementedException();
    public void WriteUInt32(uint value) => throw new NotImplementedException();
    public void WriteInt64(long value) => throw new NotImplementedException();
    public void WriteUInt64(ulong value) => throw new NotImplementedException();
    public void WriteDouble(double value) => throw new NotImplementedException();
    public void WriteString(string value) => throw new NotImplementedException();
    public void WriteBytes(ReadOnlySpan<byte> value) => throw new NotImplementedException();
    public void WriteStrings(IReadOnlyList<string> values) => throw new NotImplementedException();
}

/// <summary>Reads little-endian values and refuses anything that does not fit in the body.</summary>
internal ref struct WireReader
{
    private readonly ReadOnlySpan<byte> _data;
    private int _position;

    public WireReader(ReadOnlySpan<byte> data)
    {
        _data = data;
        _position = 0;
    }

    public int Remaining => _data.Length - _position;

    public byte ReadByte() => throw new NotImplementedException();
    public bool ReadBool() => throw new NotImplementedException();
    public ushort ReadUInt16() => throw new NotImplementedException();
    public int ReadInt32() => throw new NotImplementedException();
    public uint ReadUInt32() => throw new NotImplementedException();
    public long ReadInt64() => throw new NotImplementedException();
    public ulong ReadUInt64() => throw new NotImplementedException();
    public double ReadDouble() => throw new NotImplementedException();
    public string ReadString() => throw new NotImplementedException();
    public ReadOnlySpan<byte> ReadBytes() => throw new NotImplementedException();
    public string[] ReadStrings() => throw new NotImplementedException();

    /// <summary>Reads an item count and refuses one that cannot fit in the rest of the body.</summary>
    public int ReadCount(int smallestItemSize) => throw new NotImplementedException();

    public void ExpectEnd() => throw new NotImplementedException();
}

internal static class WireCodec
{
    public static byte[] Encode<T>(in T message) where T : IWireBody<T> => throw new NotImplementedException();
    public static T Decode<T>(ReadOnlySpan<byte> body) where T : IWireBody<T> => throw new NotImplementedException();
}
