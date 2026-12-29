using System.Globalization;
using System.Numerics;
using System.Text;
using OneWare.Vcd.Parser.Data;
using OneWare.Vcd.Parser.Helpers;
using OneWare.WaveFormViewer.Enums;
using OneWare.WaveFormViewer.Models;

namespace OneWare.WaveFormViewer;

public static class SignalConverter
{
    /// <summary>
    ///     Records and arrays are cut off after this number of characters.
    /// </summary>
    private const int MaxCompositeLength = 300;

    public static string ConvertSignal(object input, WaveModel model)
    {
        if (input is VcdCompositeValue composite) return ConvertComposite(composite, model.DataType);

        return Convert(input, model.Signal, model.DataType, model.FixedPointShift);
    }

    /// <summary>
    ///     Converts the value of a signal that is part of a record or array. <paramref name="dataType" /> is only used for
    ///     vectors.
    /// </summary>
    public static string ConvertElement(IVcdSignal signal, long time, WaveDataType dataType)
    {
        var value = signal.GetValueFromOffset(time) ?? StdLogic.U;
        if (value is VcdCompositeValue composite) return ConvertComposite(composite, dataType);

        if (signal.Type == VcdLineType.Real) dataType = WaveDataType.SignedDecimal;
        else if (signal.BitWidth == 1) dataType = WaveDataType.Binary;
        return Convert(value, signal, dataType, 0);
    }

    private static string ConvertComposite(VcdCompositeValue value, WaveDataType dataType)
    {
        var result = new StringBuilder();
        Append(value.Signal);
        if (result.Length > MaxCompositeLength) result.Remove(MaxCompositeLength, result.Length - MaxCompositeLength).Append('…');
        return result.ToString();

        void Append(VcdCompositeSignal signal)
        {
            result.Append('(');
            for (var i = 0; i < signal.Elements.Count && result.Length <= MaxCompositeLength; i++)
            {
                var (label, element) = signal.Elements[i];
                if (i > 0) result.Append(", ");
                // The range of vectors is not needed to understand the value
                if (!signal.IsArray) result.Append(label.Split('[')[0]).Append(": ");

                if (element is VcdCompositeSignal composite) Append(composite);
                else result.Append(ConvertElement(element, value.Time, dataType));
            }

            result.Append(')');
        }
    }

    private static string Convert(object input, IVcdSignal signal, WaveDataType dataType, int fixedPointShift)
    {
        var bits = GetBits(input);

        if (bits == null) return input.ToString() ?? "error";

        switch (dataType)
        {
            case WaveDataType.Binary:
                return bits;
            case WaveDataType.Decimal:
                if (!CanConvert(bits)) return "XXX";

                if (input is float or double) return input.ToString() ?? "error";
                var resultUnsigned = ConvertToUnsignedInt(bits);
                if (fixedPointShift != 0)
                    return PerformFixedPointShift(resultUnsigned, fixedPointShift)
                        .ToString(CultureInfo.InvariantCulture);
                return resultUnsigned.ToString();
            case WaveDataType.SignedDecimal:
                if (!CanConvert(bits)) return "XXX";

                if (input is float or double) return input.ToString() ?? "error";
                var resultSigned = ConvertToSignedInt(bits);
                if (fixedPointShift != 0)
                    return PerformFixedPointShift(resultSigned, fixedPointShift)
                        .ToString(CultureInfo.InvariantCulture);
                return FormatWithUnit(resultSigned, (signal as VcdSignalBase)?.Units ?? []);
            case WaveDataType.Hex:
                return ConvertToHexString(bits);
            case WaveDataType.Ascii:
                return ConvertToAsciiString(bits);
            default:
                return input.ToString() ?? "error";
        }
    }

    /// <summary>
    ///     Uses the largest unit that shows the value without decimal places.
    /// </summary>
    private static string FormatWithUnit(BigInteger value, IReadOnlyList<VcdUnit> units)
    {
        if (units.Count == 0) return value.ToString();

        var unit = value.IsZero ? units[0] : units.LastOrDefault(x => value % x.Factor == 0) ?? units[0];
        return $"{value / unit.Factor} {unit.Name}";
    }

    private static bool CanConvert(string bits)
    {
        return bits.All(x => x is '0' or '1');
    }

    private static string? GetBits(object input)
    {
        switch (input)
        {
            case StdLogic stdLogic:
                return StdLogicHelpers.GetChar(stdLogic);
            case StdLogic[] stdLogicArray:
                var binary = new StringBuilder();
                foreach (var b in stdLogicArray) binary.Append(StdLogicHelpers.GetChar(b));
                return binary.ToString();
            case float floatValue:
                return string.Join("",
                    BitConverter.GetBytes(floatValue).Select(b => System.Convert.ToString(b, 2).PadLeft(8, '0')));
            case double floatValue:
                return string.Join("",
                    BitConverter.GetBytes(floatValue).Select(b => System.Convert.ToString(b, 2).PadLeft(8, '0')));
        }

        return null;
    }

    public static string ConvertToHexString(string bitString)
    {
        if (string.IsNullOrEmpty(bitString))
            return bitString;

        var result = new StringBuilder();

        if (bitString.Length % 4 != 0) bitString = bitString.PadLeft((bitString.Length / 4 + 1) * 4, '0');

        for (var i = 0; i < bitString.Length; i += 4)
        {
            var chunk = bitString.Substring(i, 4);

            if (CanConvert(chunk))
            {
                var hexDigit = System.Convert.ToByte(chunk, 2).ToString("X1");
                result.Append(hexDigit);
            }
            else
            {
                var cleanedChunk = string.Join("", chunk.Where(x => x is not '0').Distinct());
                result.Append(cleanedChunk?.Length == 1 ? cleanedChunk[0] : 'X');
            }
        }

        return result.ToString();
    }

    public static string ConvertToAsciiString(string bitString)
    {
        if (string.IsNullOrEmpty(bitString))
            return bitString;

        var result = new StringBuilder();

        if (bitString.Length % 8 != 0) bitString = bitString.PadLeft((bitString.Length / 8 + 1) * 8, '0');

        for (var i = 0; i < bitString.Length; i += 8)
        {
            var chunk = bitString.Substring(i, 8);

            if (CanConvert(chunk))
            {
                var byteValue = System.Convert.ToByte(chunk, 2);
                result.Append((char)byteValue);
            }
            else
            {
                var cleanedChunk = string.Join("", chunk.Where(x => x is not '0').Distinct());
                result.Append(cleanedChunk?.Length == 1 ? cleanedChunk[0] : 'X');
            }
        }

        return ToLiteral(result.ToString());
    }

    public static BigInteger ConvertToSignedInt(string bitString)
    {
        if (string.IsNullOrEmpty(bitString))
            throw new ArgumentException("Invalid input: The bit string must be at least 1 bit long");
        return BigInteger.Parse(bitString, NumberStyles.AllowBinarySpecifier);
    }

    public static BigInteger ConvertToUnsignedInt(string bitString)
    {
        if (string.IsNullOrEmpty(bitString))
            throw new ArgumentException("Invalid input: The bit string must be at least 1 bit long");

        var value = BigInteger.Zero;
        foreach (var bit in bitString)
        {
            value <<= 1;
            if (bit == '1') value += 1;
        }

        return value;
    }

    public static double PerformFixedPointShift(BigInteger value, int shift)
    {
        return (double)value / Math.Pow(2, shift);
    }


    private static string ToLiteral(string input)
    {
        var sb = new StringBuilder(input.Length + 2);

        foreach (var ch in input)
            switch (ch)
            {
                case '\"':
                    sb.Append("\\\"");
                    break;
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '\0':
                    sb.Append("\\0");
                    break;
                case '\a':
                    sb.Append("\\a");
                    break;
                case '\b':
                    sb.Append("\\b");
                    break;
                case '\f':
                    sb.Append("\\f");
                    break;
                case '\n':
                    sb.Append("\\n");
                    break;
                case '\r':
                    sb.Append("\\r");
                    break;
                case '\t':
                    sb.Append("\\t");
                    break;
                case '\v':
                    sb.Append("\\v");
                    break;
                default:
                    if (char.IsControl(ch))
                        sb.AppendFormat("\\u{0:X4}", (int)ch);
                    else
                        sb.Append(ch);
                    break;
            }

        return sb.ToString();
    }
}