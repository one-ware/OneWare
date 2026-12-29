using OneWare.Vcd.Parser.Data;

namespace OneWare.Vcd.Parser.Changes;

/// <summary>
///     Stores logic vectors with 4 bits per element. The last element is always in the low half of the last byte.
/// </summary>
internal static class LogicPacking
{
    public const byte Invalid = 0xFF;

    private static readonly byte[] LogicByChar = CreateLogicByChar();

    /// <summary>
    ///     Maps a character to its <see cref="StdLogic" /> value, or to <see cref="Invalid" />.
    /// </summary>
    public static ReadOnlySpan<byte> CharToLogic => LogicByChar;

    public static int GetStride(int bitWidth)
    {
        return bitWidth / 2 + (bitWidth & 1);
    }

    private static byte[] CreateLogicByChar()
    {
        var table = new byte[256];
        Array.Fill(table, Invalid);
        const string characters = "UX01ZWLH-";
        for (var i = 0; i < characters.Length; i++)
        {
            table[characters[i]] = (byte)i;
            table[char.ToLowerInvariant(characters[i])] = (byte)i;
        }

        return table;
    }

    /// <summary>
    ///     Packs characters such as <c>01xz</c>. Short values are extended on the left like the VCD standard defines it:
    ///     with X or Z if this is the first character, otherwise with 0.
    /// </summary>
    public static void PackChars(ReadOnlySpan<byte> chars, int bitWidth, Span<byte> target)
    {
        ReadOnlySpan<byte> table = LogicByChar;
        if (chars.Length > bitWidth) chars = chars[^bitWidth..];

        if (chars.Length < bitWidth)
        {
            var fill = chars.Length > 0 ? table[chars[0]] : (byte)StdLogic.Zero;
            if (fill is not ((byte)StdLogic.X or (byte)StdLogic.Z)) fill = (byte)StdLogic.Zero;
            target.Fill((byte)((fill << 4) | fill));
            if ((bitWidth & 1) != 0) target[0] &= 0x0F;
        }

        var position = target.Length - 1;
        var i = chars.Length - 1;
        for (; i >= 1; i -= 2) target[position--] = (byte)((ToLogic(chars[i - 1]) << 4) | ToLogic(chars[i]));

        // The upper half belongs to the filled part, or is unused for odd widths.
        if (i == 0)
            target[position] = (byte)((chars.Length < bitWidth ? target[position] & 0xF0 : 0) | ToLogic(chars[0]));
    }

    private static byte ToLogic(byte character)
    {
        var value = LogicByChar[character];
        return value == Invalid ? (byte)StdLogic.DontCare : value;
    }

    /// <summary>
    ///     Packs the lowest bits of an integer.
    /// </summary>
    public static void PackInteger(long value, int bitWidth, Span<byte> target)
    {
        for (var i = target.Length - 1; i >= 0; i--)
        {
            // Two bits, each stored as 2 (zero) or 3 (one)
            target[i] = (byte)(0x22 | ((value & 2) << 3) | (value & 1));
            value >>= 2;
        }

        if ((bitWidth & 1) != 0) target[0] &= 0x0F;
    }

    /// <summary>
    ///     Packs bits that are stored with the first element in the highest bit of the first byte.
    /// </summary>
    public static void PackBits(ReadOnlySpan<byte> bits, int bitWidth, Span<byte> target)
    {
        var position = bitWidth & 1;
        target[0] = 0;
        for (var i = 0; i < bitWidth; i++, position++)
        {
            var value = (byte)(2 + ((bits[i >> 3] >> (7 - (i & 7))) & 1));
            if ((position & 1) == 0) target[position >> 1] = (byte)(value << 4);
            else target[position >> 1] |= value;
        }
    }

    public static void PackLogic(ReadOnlySpan<StdLogic> values, Span<byte> target)
    {
        var position = values.Length & 1;
        target[0] = 0;
        foreach (var value in values)
        {
            if ((position & 1) == 0) target[position >> 1] = (byte)((byte)value << 4);
            else target[position >> 1] |= (byte)value;
            position++;
        }
    }

    public static StdLogic[] Unpack(ReadOnlySpan<byte> source, int bitWidth)
    {
        var result = new StdLogic[bitWidth];
        var position = bitWidth & 1;
        for (var i = 0; i < result.Length; i++, position++)
        {
            var pair = source[position >> 1];
            result[i] = (StdLogic)((position & 1) == 0 ? pair >> 4 : pair & 0x0F);
        }

        return result;
    }
}
