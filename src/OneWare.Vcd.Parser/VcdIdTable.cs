using System.Runtime.CompilerServices;
using System.Text;

namespace OneWare.Vcd.Parser;

/// <summary>
///     Finds the index of a signal by its VCD identifier without creating strings.
/// </summary>
internal sealed class VcdIdTable
{
    // Identifiers are read as numbers with the base 96. 9 characters fit into 64 bits.
    private const int Base = 96;
    private const int MaxShortIdLength = 9;
    private const int MaxDirectSize = Base * Base * Base;

    private readonly int[] _direct;
    private readonly Dictionary<string, int> _longIds = new();
    private readonly Dictionary<ulong, int> _shortIds = new();

    public VcdIdTable(IEnumerable<string> ids)
    {
        var index = 0;
        ulong maxDirect = 0;
        foreach (var id in ids)
        {
            if (TryGetKey(Encoding.UTF8.GetBytes(id), out var key))
            {
                _shortIds[key] = index;
                if (key < MaxDirectSize) maxDirect = Math.Max(maxDirect, key);
            }
            else
            {
                _longIds[id] = index;
            }

            index++;
        }

        _direct = new int[maxDirect + 1];
        Array.Fill(_direct, -1);
        foreach (var (key, value) in _shortIds)
            if (key < (ulong)_direct.Length)
                _direct[key] = value;
    }

    private static bool TryGetKey(ReadOnlySpan<byte> id, out ulong key)
    {
        key = 0;
        if (id.Length > MaxShortIdLength) return false;
        foreach (var character in id)
        {
            if (character is <= (byte)' ' or > 127) return false;
            key = key * Base + character - ' ';
        }

        return true;
    }

    /// <summary>
    ///     Reads the identifier at <paramref name="position" /> and moves the position behind it. Returns a negative number
    ///     for unknown identifiers.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Read(ReadOnlySpan<byte> data, ref int position)
    {
        var start = position;
        ulong key = 0;
        var allBits = 0;

        while (position < data.Length)
        {
            var character = data[position];
            if (character <= ' ') break;
            key = key * Base + character - ' ';
            allBits |= character;
            position++;
        }

        if (position - start > MaxShortIdLength || allBits > 127)
            return _longIds.GetValueOrDefault(Encoding.UTF8.GetString(data[start..position]), -1);
        if (key < (ulong)_direct.Length) return _direct[key];
        return _shortIds.GetValueOrDefault(key, -1);
    }
}
