using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using OneWare.Vcd.Parser.Changes;
using OneWare.Vcd.Parser.Data;

namespace OneWare.Vcd.Parser;

/// <summary>
///     Reads the value changes of a VCD file. Has no state, so different parts of a file can be parsed in parallel.
/// </summary>
internal sealed class VcdChangeParser(VcdIdTable ids)
{
    /// <summary>
    ///     Parses complete lines, for example:
    ///     <code>
    ///     #78083021000
    ///     0!
    ///     b1010 "
    ///     r3.14 #
    ///     </code>
    ///     Unknown content is skipped.
    /// </summary>
    public void Parse(ReadOnlySpan<byte> data, ChangeBatch batch)
    {
        var charToLogic = LogicPacking.CharToLogic;
        var position = 0;

        while (true)
        {
            while (position < data.Length && data[position] <= ' ') position++;
            if (position == data.Length) return;

            var first = data[position];
            var logic = charToLogic[first];

            if (logic != LogicPacking.Invalid)
            {
                position++;
                var index = ids.Read(data, ref position);
                if (index < 0) continue;

                var buffer = batch.GetBuffer(index);
                if (buffer.Kind == ChangeKind.Logic) buffer.Add(batch.TimeIndex)[0] = logic;
                else AddVector(buffer, batch.TimeIndex, [first]);
                continue;
            }

            switch (first)
            {
                case (byte)'#':
                    position++;
                    ReadTime(data, ref position, batch);
                    break;
                case (byte)'b' or (byte)'B':
                {
                    position++;
                    var value = ReadWord(data, ref position);
                    SkipSpaces(data, ref position);
                    var index = ids.Read(data, ref position);
                    if (index >= 0 && value.Length > 0) AddVector(batch.GetBuffer(index), batch.TimeIndex, value);
                    break;
                }
                case (byte)'r' or (byte)'R':
                {
                    position++;
                    var value = ReadWord(data, ref position);
                    SkipSpaces(data, ref position);
                    var index = ids.Read(data, ref position);
                    if (index >= 0) AddReal(batch.GetBuffer(index), batch.TimeIndex, value);
                    break;
                }
                case (byte)'s' or (byte)'S':
                {
                    position++;
                    var value = ReadWord(data, ref position);
                    SkipSpaces(data, ref position);
                    var index = ids.Read(data, ref position);
                    if (index < 0) break;
                    var buffer = batch.GetBuffer(index);
                    if (buffer.Kind == ChangeKind.Text)
                        buffer.AddText(batch.TimeIndex, Encoding.UTF8.GetString(value));
                    break;
                }
                case (byte)'$':
                    // The values inside of $dumpvars and similar commands are normal changes
                    if (ReadWord(data, ref position).SequenceEqual("$comment"u8))
                        while (position < data.Length)
                        {
                            SkipWhitespace(data, ref position);
                            if (ReadWord(data, ref position).SequenceEqual("$end"u8)) break;
                        }

                    break;
                default:
                    ReadWord(data, ref position);
                    break;
            }
        }
    }

    /// <summary>
    ///     Parses the end of a file that has no line break. A time is ignored, as it could be cut off.
    /// </summary>
    public void ParseLastLine(ReadOnlySpan<byte> data, ChangeBatch batch)
    {
        if (data.Length > 0 && data[0] != '#') Parse(data, batch);
    }

    private static void ReadTime(ReadOnlySpan<byte> data, ref int position, ChangeBatch batch)
    {
        var start = position;
        var time = 0L;
        while (position < data.Length && data[position] is >= (byte)'0' and <= (byte)'9')
            time = time * 10 + (data[position++] - '0');

        if (position > start) batch.SetTime(time);
        ReadWord(data, ref position);
    }

    private static void AddVector(ChangeBuffer buffer, int time, ReadOnlySpan<byte> value)
    {
        switch (buffer.Kind)
        {
            case ChangeKind.Vector:
                LogicPacking.PackChars(value, buffer.BitWidth, buffer.Add(time));
                buffer.DropLastIfUnchanged();
                break;
            case ChangeKind.Logic:
                LogicPacking.PackChars(value, 1, buffer.Add(time));
                break;
        }
    }

    private static void AddReal(ChangeBuffer buffer, int time, ReadOnlySpan<byte> value)
    {
        if (buffer.Kind is not (ChangeKind.Double or ChangeKind.Float)) return;

        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            // C based simulators write "inf" instead of "Infinity"
            if (value.EndsWith("inf"u8))
                number = value[0] == '-' ? double.NegativeInfinity : double.PositiveInfinity;
            else number = double.NaN;
        }

        if (buffer.Kind == ChangeKind.Double) MemoryMarshal.Write(buffer.Add(time), number);
        else MemoryMarshal.Write(buffer.Add(time), (float)number);
    }

    private static ReadOnlySpan<byte> ReadWord(ReadOnlySpan<byte> data, ref int position)
    {
        var start = position;
        while (position < data.Length && data[position] > ' ') position++;
        return data[start..position];
    }

    private static void SkipSpaces(ReadOnlySpan<byte> data, ref int position)
    {
        while (position < data.Length && data[position] is (byte)' ' or (byte)'\t') position++;
    }

    private static void SkipWhitespace(ReadOnlySpan<byte> data, ref int position)
    {
        while (position < data.Length && data[position] <= ' ') position++;
    }
}
