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

    public WireWriter(int capacity = 256) => _buffer = new byte[Math.Max(capacity, 16)];

    public int Length => _length;
    public ReadOnlySpan<byte> Written => _buffer.AsSpan(0, _length);

    public void Reset() => _length = 0;

    public void WriteByte(byte value) => Take(1)[0] = value;

    public void WriteBool(bool value) => Take(1)[0] = value ? (byte)1 : (byte)0;

    public void WriteUInt16(ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(Take(2), value);

    public void WriteInt32(int value) => BinaryPrimitives.WriteInt32LittleEndian(Take(4), value);

    public void WriteUInt32(uint value) => BinaryPrimitives.WriteUInt32LittleEndian(Take(4), value);

    public void WriteInt64(long value) => BinaryPrimitives.WriteInt64LittleEndian(Take(8), value);

    public void WriteUInt64(ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(Take(8), value);

    public void WriteDouble(double value) => BinaryPrimitives.WriteDoubleLittleEndian(Take(8), value);

    public void WriteString(string value)
    {
        var size = Encoding.UTF8.GetByteCount(value);
        WriteInt32(size);
        Encoding.UTF8.GetBytes(value, Take(size));
    }

    public void WriteBytes(ReadOnlySpan<byte> value)
    {
        WriteInt32(value.Length);
        value.CopyTo(Take(value.Length));
    }

    public void WriteStrings(IReadOnlyList<string> values)
    {
        WriteInt32(values.Count);

        for (var i = 0; i < values.Count; i++) {
            WriteString(values[i]);
        }
    }

    public void WriteInt32s(IReadOnlyList<int> values)
    {
        WriteInt32(values.Count);

        for (var i = 0; i < values.Count; i++) {
            WriteInt32(values[i]);
        }
    }

    /// <summary>Leaves room at the current position and returns where it is.</summary>
    public int Skip(int count)
    {
        var position = _length;
        Take(count);

        return position;
    }

    public void PatchInt32(int position, int value) => BinaryPrimitives.WriteInt32LittleEndian(_buffer.AsSpan(position, 4), value);

    public void PatchByte(int position, byte value) => _buffer[position] = value;

    private Span<byte> Take(int count)
    {
        if (_length + count > _buffer.Length) {
            Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, _length + count));
        }

        var span = _buffer.AsSpan(_length, count);
        _length += count;

        return span;
    }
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

    public byte ReadByte() => Take(1)[0];

    public bool ReadBool() => Take(1)[0] switch
    {
        0 => false,
        1 => true,
        var other => throw new WireFormatException($"A yes or no value was {other}."),
    };

    public ushort ReadUInt16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

    public int ReadInt32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

    public uint ReadUInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

    public long ReadInt64() => BinaryPrimitives.ReadInt64LittleEndian(Take(8));

    public ulong ReadUInt64() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));

    public double ReadDouble() => BinaryPrimitives.ReadDoubleLittleEndian(Take(8));

    public string ReadString() => Encoding.UTF8.GetString(ReadBytes());

    public ReadOnlySpan<byte> ReadBytes()
    {
        var size = ReadInt32();

        if (size < 0 || size > Remaining) {
            throw new WireFormatException($"A value says it is {size} bytes long, but {Remaining} bytes are left.");
        }

        return Take(size);
    }

    public string[] ReadStrings()
    {
        var values = new string[ReadCount(smallestItemSize: 4)];

        for (var i = 0; i < values.Length; i++) {
            values[i] = ReadString();
        }

        return values;
    }

    public int[] ReadInt32s()
    {
        var values = new int[ReadCount(smallestItemSize: 4)];

        for (var i = 0; i < values.Length; i++) {
            values[i] = ReadInt32();
        }

        return values;
    }

    /// <summary>Reads an item count and refuses one that cannot fit in the rest of the body.</summary>
    public int ReadCount(int smallestItemSize)
    {
        var count = ReadInt32();

        if (count < 0 || (long)count * smallestItemSize > Remaining) {
            throw new WireFormatException($"A list says it has {count} items, but {Remaining} bytes are left.");
        }

        return count;
    }

    public void ExpectEnd()
    {
        if (Remaining != 0) {
            throw new WireFormatException($"{Remaining} bytes are left over after the message.");
        }
    }

    private ReadOnlySpan<byte> Take(int count)
    {
        if (count > Remaining) {
            throw new WireFormatException($"The message ends {count - Remaining} bytes too early.");
        }

        var span = _data.Slice(_position, count);
        _position += count;

        return span;
    }
}

internal static class WireCodec
{
    /// <summary>Refuses a number that is not a member of the enum. A message with such a value is malformed.</summary>
    public static T Known<T>(T value) where T : struct, Enum =>
        Enum.IsDefined(value) ? value : throw new WireFormatException($"{value} is not a known {typeof(T).Name}.");

    [ThreadStatic]
    private static WireWriter? _spare;

    public static byte[] Encode<T>(in T message) where T : IWireBody<T>
    {
        // A body can encode another body, so only return the writer after copying the result.
        var writer = _spare ?? new WireWriter();
        _spare = null;
        writer.Reset();
        message.Write(writer);
        var bytes = writer.Written.ToArray();

        if (writer.Length <= 4096) {
            _spare = writer;
        }

        return bytes;
    }

    public static T Decode<T>(ReadOnlySpan<byte> body) where T : IWireBody<T>
    {
        var reader = new WireReader(body);
        var message = T.Read(ref reader);
        reader.ExpectEnd();

        return message;
    }

    public static void WriteList<T>(WireWriter writer, T[] items) where T : IWireBody<T>
    {
        writer.WriteInt32(items.Length);

        foreach (var item in items) {
            item.Write(writer);
        }
    }

    public static T[] ReadList<T>(ref WireReader reader, int smallestItemSize) where T : IWireBody<T>
    {
        var items = new T[reader.ReadCount(smallestItemSize)];

        for (var i = 0; i < items.Length; i++) {
            items[i] = T.Read(ref reader);
        }

        return items;
    }
}
