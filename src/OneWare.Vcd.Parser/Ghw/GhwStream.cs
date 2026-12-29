using System.Buffers.Binary;

namespace OneWare.Vcd.Parser.Ghw;

/// <summary>
///     Reads the number formats of GHW files.
/// </summary>
internal sealed class GhwStream(Stream stream) : IDisposable
{
    private readonly byte[] _buffer = new byte[256 * 1024];
    private int _length;
    private int _offset;

    public bool IsBigEndian { get; set; }
    public long Position => stream.Position - _length + _offset;
    public long Length => stream.Length;

    public void Dispose()
    {
        stream.Dispose();
    }

    public void Seek(long position)
    {
        stream.Position = position;
        _offset = _length = 0;
    }

    public bool TryReadByte(out byte value)
    {
        if (_offset == _length)
        {
            _offset = 0;
            _length = stream.Read(_buffer);
            if (_length == 0)
            {
                value = 0;
                return false;
            }
        }

        value = _buffer[_offset++];
        return true;
    }

    public byte ReadByte()
    {
        return TryReadByte(out var value) ? value : throw new EndOfStreamException();
    }

    public void ReadBytes(Span<byte> target)
    {
        for (var i = 0; i < target.Length; i++) target[i] = ReadByte();
    }

    public int ReadInt32()
    {
        Span<byte> data = stackalloc byte[4];
        ReadBytes(data);
        return IsBigEndian ? BinaryPrimitives.ReadInt32BigEndian(data) : BinaryPrimitives.ReadInt32LittleEndian(data);
    }

    public long ReadInt64()
    {
        Span<byte> data = stackalloc byte[8];
        ReadBytes(data);
        return IsBigEndian ? BinaryPrimitives.ReadInt64BigEndian(data) : BinaryPrimitives.ReadInt64LittleEndian(data);
    }

    /// <summary>
    ///     Reads an unsigned number with a variable size.
    /// </summary>
    public int ReadUnsigned()
    {
        uint result = 0;
        var shift = 0;
        byte next;
        do
        {
            next = ReadByte();
            result |= (uint)(next & 0x7F) << shift;
            shift += 7;
        } while ((next & 0x80) != 0);

        return checked((int)result);
    }

    /// <summary>
    ///     Reads a signed number with a variable size.
    /// </summary>
    public long ReadSigned()
    {
        long result = 0;
        var shift = 0;
        byte next;
        do
        {
            next = ReadByte();
            result |= (long)(next & 0x7F) << shift;
            shift += 7;
        } while ((next & 0x80) != 0);

        if (shift < 64 && (next & 0x40) != 0) result |= -1L << shift;
        return result;
    }

    /// <summary>
    ///     Reads the name of a section, or returns <see langword="null" /> at the end of the file.
    /// </summary>
    public string? ReadTag()
    {
        if (!TryReadByte(out var first)) return null;
        Span<char> tag = [(char)first, (char)ReadByte(), (char)ReadByte()];
        ReadByte();
        return new string(tag);
    }

    public void ExpectTag(string tag)
    {
        var actual = ReadTag();
        if (actual != tag) throw new InvalidDataException($"Expected {tag} in GHW file, but found {actual}");
    }
}
