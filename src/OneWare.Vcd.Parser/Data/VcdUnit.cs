namespace OneWare.Vcd.Parser.Data;

/// <summary>
///     Unit of a physical type, for example <c>ns</c>. <paramref name="Factor" /> is its size in the smallest unit.
/// </summary>
public sealed record VcdUnit(string Name, long Factor);
