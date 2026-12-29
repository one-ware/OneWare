using System.IO.Compression;

namespace OneWare.Vcd.Parser.Fst;

/// <summary>
///     Decompresses the three formats used inside of FST files.
/// </summary>
internal static class FstCompression
{
    // No supported format compresses better than this. Protects against huge allocations for damaged files.
    private const int MaxRatio = 1100;

    public static byte[] Allocate(ulong size, long compressedSize)
    {
        if (size > int.MaxValue || size > (ulong)compressedSize * MaxRatio + 1024)
            throw new InvalidDataException("The FST file contains an invalid block size");
        return new byte[size];
    }

    public static byte[] DecompressZlib(byte[] source, ulong size)
    {
        var target = Allocate(size, source.Length);
        using var stream = new ZLibStream(new MemoryStream(source), CompressionMode.Decompress);
        stream.ReadExactly(target);
        return target;
    }

    public static byte[] DecompressGzip(byte[] source, ulong size)
    {
        var target = Allocate(size, source.Length);
        using var stream = new GZipStream(new MemoryStream(source), CompressionMode.Decompress);
        stream.ReadExactly(target);
        return target;
    }

    /// <summary>
    ///     Decompresses a raw LZ4 block.
    /// </summary>
    public static byte[] DecompressLz4(ReadOnlySpan<byte> source, ulong size)
    {
        var target = Allocate(size, source.Length);
        var input = 0;
        var output = 0;

        while (input < source.Length)
        {
            var token = source[input++];

            var literals = ReadLz4Length(source, ref input, token >> 4);
            source.Slice(input, literals).CopyTo(target.AsSpan(output));
            input += literals;
            output += literals;

            // The last sequence only has literals
            if (input >= source.Length) break;

            var distance = source[input] | (source[input + 1] << 8);
            input += 2;
            var length = ReadLz4Length(source, ref input, token & 0x0F) + 4;
            CopyMatch(target, ref output, distance, length);
        }

        if (output != target.Length) throw new InvalidDataException("Invalid LZ4 data in FST file");
        return target;
    }

    private static int ReadLz4Length(ReadOnlySpan<byte> source, ref int input, int length)
    {
        if (length != 15) return length;
        byte next;
        do
        {
            next = source[input++];
            length = checked(length + next);
        } while (next == 255);

        return length;
    }

    /// <summary>
    ///     Decompresses FastLZ data of level 1 and 2.
    /// </summary>
    public static byte[] DecompressFastLz(ReadOnlySpan<byte> source, ulong size)
    {
        const int maxShortDistance = 8191;

        var target = Allocate(size, source.Length);
        if (source.Length == 0) return target;

        var isLevel2 = source[0] >> 5 == 1;
        var input = 0;
        var output = 0;
        var control = source[input++] & 31;

        while (true)
        {
            if (control >= 32)
            {
                var length = (control >> 5) - 1;
                var distance = (control & 31) << 8;

                if (length == 6)
                {
                    byte next;
                    do
                    {
                        next = source[input++];
                        length += next;
                    } while (isLevel2 && next == 255);
                }

                var low = source[input++];
                distance += low;
                if (isLevel2 && low == 255 && distance == maxShortDistance)
                {
                    distance = maxShortDistance + (source[input] << 8) + source[input + 1];
                    input += 2;
                }

                CopyMatch(target, ref output, distance + 1, length + 3);
            }
            else
            {
                var literals = control + 1;
                source.Slice(input, literals).CopyTo(target.AsSpan(output));
                input += literals;
                output += literals;
            }

            if (input >= source.Length) break;
            control = source[input++];
        }

        if (output != target.Length) throw new InvalidDataException("Invalid FastLZ data in FST file");
        return target;
    }

    private static void CopyMatch(byte[] target, ref int output, int distance, int length)
    {
        if (distance < 1 || distance > output || length > target.Length - output)
            throw new InvalidDataException("Invalid compressed data in FST file");

        // Source and target can overlap to repeat a pattern
        for (var i = 0; i < length; i++, output++) target[output] = target[output - distance];
    }
}
