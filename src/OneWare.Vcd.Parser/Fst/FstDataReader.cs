using System.Text;

namespace OneWare.Vcd.Parser.Fst;

/// <summary>
///     Reads the number formats of FST files from memory.
/// </summary>
internal ref struct FstDataReader(ReadOnlySpan<byte> data)
{
    private readonly ReadOnlySpan<byte> _data = data;

    public int Position { get; private set; }
    public readonly bool IsAtEnd => Position >= _data.Length;

    public byte ReadByte()
    {
        return _data[Position++];
    }

    public ReadOnlySpan<byte> ReadBytes(int count)
    {
        var result = _data.Slice(Position, count);
        Position += count;
        return result;
    }

    public ReadOnlySpan<byte> ReadToEnd()
    {
        return ReadBytes(_data.Length - Position);
    }

    public ulong ReadVarUInt()
    {
        ulong result = 0;
        var shift = 0;
        byte next;
        do
        {
            next = _data[Position++];
            result |= (ulong)(next & 0x7F) << shift;
            shift += 7;
        } while ((next & 0x80) != 0);

        return result;
    }

    public int ReadVarInt32()
    {
        return checked((int)ReadVarUInt());
    }

    public long ReadSignedVarInt()
    {
        long result = 0;
        var shift = 0;
        byte next;
        do
        {
            next = _data[Position++];
            result |= (long)(next & 0x7F) << shift;
            shift += 7;
        } while ((next & 0x80) != 0);

        if (shift < 64 && (next & 0x40) != 0) result |= -1L << shift;
        return result;
    }

    public string ReadString()
    {
        var length = _data[Position..].IndexOf((byte)0);
        if (length < 0) throw new InvalidDataException("Unexpected end of the FST hierarchy");
        var result = Encoding.UTF8.GetString(_data.Slice(Position, length));
        Position += length + 1;
        return result;
    }
}
