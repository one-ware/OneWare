using OneWare.Essentials.Models;
using OneWare.Essentials.PackageManager.Compatibility;

namespace OneWare.Core.Models;

public class Plugin : IPlugin
{
    public Plugin(string id, string path)
    {
        Id = id;
        Path = path;
    }

    public string Id { get; }

    public string Path { get; }

    public bool IsCompatible => CompatibilityReport?.IsCompatible ?? false;

    public CompatibilityReport? CompatibilityReport { get; set; }
}