using OneWare.UniversalFpgaProjectSystem.Fpga;
using OneWare.UniversalFpgaProjectSystem.Models;

namespace OneWare.UniversalFpgaProjectSystem.Services;

public interface IFpgaToolchain
{
    public string Id { get; }

    public string Name { get; }

    /// <summary>
    /// Per-pin properties this toolchain wants to expose and persist in the constraint editor.
    /// Override in toolchain implementations to declare properties such as IO Voltage.
    /// </summary>
    public IEnumerable<PinPropertyDefinition> PinProperties => [];

    /// <summary>
    /// Whether this toolchain can extract the top-level I/O nodes from an elaborated netlist
    /// (see <see cref="ExtractNetlistNodesAsync"/>). Enables netlist-based pin planning in the constraint editor.
    /// </summary>
    public bool SupportsNetlistNodes => false;

    /// <summary>
    /// Elaborates/synthesizes the project's design (respecting defines, parameters and generics) and returns the
    /// I/O nodes of the resulting top-level netlist. Returns <c>null</c> if the netlist could not be created.
    /// </summary>
    public Task<IEnumerable<FpgaNode>?> ExtractNetlistNodesAsync(UniversalFpgaProjectRoot project) =>
        Task.FromResult<IEnumerable<FpgaNode>?>(null);

    public void OnProjectCreated(UniversalFpgaProjectRoot project);

    public void LoadConnections(UniversalFpgaProjectRoot project, FpgaModel fpga);

    public void SaveConnections(UniversalFpgaProjectRoot project, FpgaModel fpga);

    public Task<bool> CompileAsync(UniversalFpgaProjectRoot project, FpgaModel fpga);
}