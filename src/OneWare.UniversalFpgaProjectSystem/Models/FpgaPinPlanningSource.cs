namespace OneWare.UniversalFpgaProjectSystem.Models;

/// <summary>
/// Where the constraint editor takes the I/O nodes of the design from.
/// </summary>
public enum FpgaPinPlanningSource
{
    /// <summary>Ports parsed from the RTL source of the top entity.</summary>
    Rtl,

    /// <summary>Ports of the elaborated netlist, created by the toolchain (defines, parameters and generics applied).</summary>
    Netlist
}
