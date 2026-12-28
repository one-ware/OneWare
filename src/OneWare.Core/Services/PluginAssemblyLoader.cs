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
    ///     Orders plugin folders so plugins that extend another plugin are loaded after it.
    /// </summary>
    public static IReadOnlyList<string> SortByDependencies(IEnumerable<string> pluginPaths)
    {
        var infos = pluginPaths.Select(Describe).ToList();
        return PluginLoadOrder.Sort(infos).Select(x => x.Path).ToList();
    }
}
