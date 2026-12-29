using OneWare.Vcd.Parser.Data;

namespace OneWare.Vcd.Parser.Ghw;

/// <summary>
///     A VHDL type. Subtypes of scalars are replaced by their base type.
/// </summary>
internal abstract record GhwType;

internal enum GhwScalarKind
{
    /// <summary>Two values, stored as one byte</summary>
    B2,

    /// <summary>Up to 256 values, stored as one byte</summary>
    E8,
    I32,
    I64,
    F64
}

internal sealed record GhwScalar(GhwScalarKind Kind, string[] Literals) : GhwType
{
    public bool IsStdLogic { get; set; }

    /// <summary>
    ///     Units of a physical type, from the smallest to the largest.
    /// </summary>
    public IReadOnlyList<VcdUnit> Units { get; init; } = [];

    /// <summary>
    ///     Whether the type is shown as wave and not as text.
    /// </summary>
    public bool IsLogic => Kind == GhwScalarKind.B2 || IsStdLogic;
}

internal sealed record GhwArray(GhwType Element, GhwType[] Dimensions) : GhwType;

internal sealed record GhwArraySubtype(GhwArray Base, GhwType Element, GhwRange[] Ranges) : GhwType;

internal sealed record GhwRecord((string Name, GhwType Type)[] Fields) : GhwType;

internal readonly record struct GhwRange(bool IsDownto, long Left, long Right)
{
    public long Length => Math.Max(0, (IsDownto ? Left - Right : Right - Left) + 1);

    public long GetIndex(long position)
    {
        return IsDownto ? Left - position : Left + position;
    }
}
