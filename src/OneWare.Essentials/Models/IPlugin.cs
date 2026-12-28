using OneWare.Essentials.PackageManager.Compatibility;

namespace OneWare.Essentials.Models;

public interface IPlugin
{
    public string Id { get; }

    public string Path { get; }

    /// <summary>
    /// True if the plugin passed the compatibility check and was loaded.
    /// </summary>
    public bool IsCompatible { get; }

    /// <summary>
    /// Result of the compatibility check, including the reasons why a plugin was not loaded.
    /// </summary>
    public CompatibilityReport? CompatibilityReport { get; }
}