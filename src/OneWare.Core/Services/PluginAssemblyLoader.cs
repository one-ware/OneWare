using System.Reflection;
using OneWare.Essentials.PackageManager.Compatibility;

namespace OneWare.Core.Services;

public static class PluginAssemblyLoader
{
    public static bool TryGetManagedAssemblyName(string filePath, out AssemblyName assemblyName)
    {
        try
        {
            assemblyName = AssemblyName.GetAssemblyName(filePath);
            return true;
        }
        catch (BadImageFormatException)
        {
        }
        catch (FileLoadException)
        {
        }

        assemblyName = null!;
        return false;
    }

    /// <summary>
    ///     Reads the assemblies a plugin requires (<c>oneware-plugin.json</c>) and the managed assemblies it ships.
    /// </summary>
    public static PluginLoadInfo Describe(string pluginPath)
    {
        var required = new List<string>();
        var provided = new List<string>();

        try
        {
            if (PluginManifest.Load(pluginPath) is { } manifest)
                required.AddRange(manifest.Dependencies.Keys);

            foreach (var file in PluginAssemblyFiles.Enumerate(pluginPath))
                if (TryGetManagedAssemblyName(file, out var name) && name.Name != null)
                    provided.Add(name.Name);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // An unreadable plugin keeps its position, loading it reports the actual problem
        }

        return new PluginLoadInfo(pluginPath, required, provided);
    }

    /// <summary>
    ///     Id of a plugin that is not installed, for example a build output: the id of its manifest, or the folder name.
    /// </summary>
    public static string GetPluginId(string pluginPath)
    {
        return PluginManifest.Load(pluginPath)?.Id ?? GetFolderName(pluginPath);
    }

    /// <summary>
    ///     Name of the plugin folder. Installed plugins are stored in a folder with their package id.
    /// </summary>
    public static string GetFolderName(string pluginPath)
    {
        return Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(pluginPath)));
    }

    /// <summary>
    ///     Splits the value of <c>--modules</c> / <c>ONEWARE_MODULES</c>, plugin folders separated by <c>;</c>.
    /// </summary>
    public static IReadOnlyList<string> ParseModulePaths(string? value)
    {
        return value == null
            ? []
            : value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(Path.GetFullPath)
                .ToList();
    }

    /// <summary>
    ///     Selects the plugins to load. A plugin given with <c>--modules</c> replaces the installed plugin with the
    ///     same id, so a plugin can be developed without uninstalling its released version.
    /// </summary>
    public static IReadOnlyList<string> SelectPlugins(IEnumerable<string> modulePaths, IEnumerable<string> installedPaths)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var modules = modulePaths.Where(path => ids.Add(GetPluginId(path))).ToList();

        return
        [
            .. modules,
            .. installedPaths.Where(path => !ids.Contains(GetFolderName(path)) && !ids.Contains(GetPluginId(path)))
        ];
    }

    /// <summary>
    ///     Orders plugin folders so plugins that extend another plugin are loaded after it.
    /// </summary>
    public static IReadOnlyList<string> SortByDependencies(IEnumerable<string> pluginPaths)
    {
        var infos = pluginPaths.Select(Describe).ToList();
        return PluginLoadOrder.Sort(infos).Select(x => x.Path).ToList();
    }
}
