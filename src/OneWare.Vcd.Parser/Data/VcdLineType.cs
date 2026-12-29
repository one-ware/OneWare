namespace OneWare.Vcd.Parser.Data;

public enum VcdLineType
{
    Reg,
    Wire,
    Integer,
    Vector,
    Real,
    Event,
    Parameter,
    String,

    /// <summary>
    ///     A record or array, see <see cref="VcdCompositeSignal" />.
    /// </summary>
    Composite
}
