using OneWare.Essentials.Helpers;

namespace OneWare.Essentials.PackageManager.Compatibility;

/// <summary>
///     Finds the assemblies of a plugin that are used on the current platform.
/// </summary>
public static class PluginAssemblyFiles
{
    /// <summary>
    ///     All <c>*.dll</c> files of the plugin folder that apply to the current platform. They may be native libraries.
    /// </summary>
    public static IEnumerable<string> Enumerate(string pluginPath)
    {
        return Directory.GetFiles(pluginPath, "*.dll", SearchOption.AllDirectories)
            .Where(file => IsForCurrentPlatform(pluginPath, file));
    }

    // Usually all managed DLLs are in the base dir of a plugin. Some libraries ship in runtimes/arch/lib/...
    public static bool IsForCurrentPlatform(string pluginPath, string filePath)
    {
        var relativePath = Path.GetRelativePath(pluginPath, filePath);
        var pathSegments = relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (pathSegments.Length < 2 || !pathSegments[0].Equals("runtimes", StringComparison.OrdinalIgnoreCase))
            return true;

        if (pathSegments.Length < 4)
            return false;

        return pathSegments[1].Equals(PlatformHelper.PlatformIdentifier, StringComparison.OrdinalIgnoreCase)
               && pathSegments[2].Equals("lib", StringComparison.OrdinalIgnoreCase);
    }
}
