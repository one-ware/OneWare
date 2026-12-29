using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OneWare.Core.Models;
using OneWare.Core.ModuleLogic;
using OneWare.Essentials.Enums;
using OneWare.Essentials.Helpers;
using OneWare.Essentials.Models;
using OneWare.Essentials.PackageManager.Compatibility;
using OneWare.Essentials.Services;

namespace OneWare.Core.Services;

public class PluginService : IPluginService
{
    private readonly IPaths _paths;
    private readonly OneWareModuleCatalog _moduleCatalog;
    private readonly OneWareModuleManager _moduleManager;
    private readonly ModuleServiceRegistry _moduleServiceRegistry;
    private readonly IApplicationStateService _applicationStateService;
    private readonly IBinaryCacheService _binaryCacheService;

    private readonly string _pluginDirectory;
    public PluginService(OneWareModuleCatalog moduleCatalog, OneWareModuleManager moduleManager,
        ModuleServiceRegistry moduleServiceRegistry, IPaths paths, IApplicationStateService applicationStateService,
        IBinaryCacheService binaryCacheService)
    {
        _binaryCacheService = binaryCacheService;
        _paths = paths;
        _moduleCatalog = moduleCatalog;
        _moduleManager = moduleManager;
        _moduleServiceRegistry = moduleServiceRegistry;
        _applicationStateService = applicationStateService;
        
        _pluginDirectory = Path.Combine(paths.SessionDirectory, "Plugins");
    }

    private readonly Dictionary<string, Version> _pluginAssemblies = new(StringComparer.OrdinalIgnoreCase);

    private readonly List<IPlugin> _installedPlugins = [];

    public IReadOnlyList<IPlugin> InstalledPlugins => _installedPlugins;

    public IReadOnlyDictionary<string, Version> PluginAssemblies => _pluginAssemblies;

    public IReadOnlyList<IPlugin> AddPlugins(IEnumerable<string> paths)
    {
        return PluginAssemblyLoader.SortByDependencies(paths).Select(AddPlugin).ToList();
    }

    public IPlugin AddPlugin(string path)
    {
        var initialAssemblies = AppDomain.CurrentDomain.GetAssemblies().ToHashSet();

        var plugin = new Plugin(
            IsInstalled(path) ? PluginAssemblyLoader.GetFolderName(path) : PluginAssemblyLoader.GetPluginId(path), path);
        _installedPlugins.Add(plugin);

        var compatibility = PluginCompatibilityChecker.CheckCompatibilityPath(path, _pluginAssemblies);
        plugin.CompatibilityReport = compatibility;

        if (!compatibility.IsCompatible)
        {
            ContainerLocator.Container?.Resolve<ILogger>().Error($"Plugin {path} failed loading:\n{compatibility.Report}", null, false);
            _applicationStateService.AddNotification(new ApplicationNotification()
            {
                Kind = ApplicationNotificationKind.Error,
                Message = $"{Path.GetFileName(path)} was not loaded. {compatibility.Summary}"
            });
            return plugin;
        }

        foreach (var issue in compatibility.Issues.Where(x => x.Kind == CompatibilityRecordKind.MissingApi))
            ContainerLocator.Container?.Resolve<ILogger>().Warning(
                $"A library of plugin {plugin.Id} uses {issue.Detail}, which {issue.Dependency} no longer provides.");

        try
        {
            // Plugins are loaded from a copy so the installed package can be updated while it is loaded.
            // The cached copy is reused across sessions until the plugin changes.
            var realPath = _binaryCacheService.GetOrCreateCopy("Plugins",
                               Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))), path)
                           ?? CreateSessionCopy(path);

            var addedModules = LoadModulesFromPath(realPath);

            if (addedModules.Count > 0 && ContainerLocator.Container != null)
            {
                var pluginServices = new ServiceCollection();
                _moduleManager.RegisterModuleServices(pluginServices, addedModules);
                _moduleServiceRegistry.AddDescriptors(pluginServices);
                if (_moduleManager.InitializationCompleted)
                    _moduleManager.InitializeModules(ContainerLocator.Current, addedModules);
            }

            //We should not use that anymore, since it can break compatibility with code signed apps
            //We keep it for now except on MacOS
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                PluginNativeLibraryResolver.Configure(
                    realPath,
                    AppDomain.CurrentDomain.GetAssemblies().Where(assembly => !initialAssemblies.Contains(assembly)),
                    assembly => ContainerLocator.Container?.Resolve<ILogger>().Warning(
                        $"Skipping resolver setup for {assembly.FullName}, resolver already set."));
        }
        catch (Exception e)
        {
            ContainerLocator.Container.Resolve<ILogger>().Error(e.Message, e);
        }

        return plugin;
    }

    private bool IsInstalled(string path)
    {
        var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));
        return parent != null &&
               string.Equals(parent, Path.TrimEndingDirectorySeparator(Path.GetFullPath(_paths.PluginsDirectory)),
                   OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    private string CreateSessionCopy(string path)
    {
        var realPath = Path.Combine(_pluginDirectory, Path.GetFileName(path));
        if (Directory.Exists(realPath)) Directory.Delete(realPath, true);
        PlatformHelper.CopyDirectory(path, realPath);
        return realPath;
    }

    public void RemovePlugin(IPlugin plugin)
    {
        try
        {
            // Folders given with --modules belong to the developer of the plugin
            if (IsInstalled(plugin.Path) && Directory.Exists(plugin.Path)) Directory.Delete(plugin.Path, true);
            _installedPlugins.Remove(plugin);
        }
        catch (Exception e)
        {
            ContainerLocator.Container.Resolve<ILogger>().Error(e.Message, e);
        }
    }

    private IReadOnlyList<IOneWareModule> LoadModulesFromPath(string path)
    {
        var assemblies = new List<Assembly>();
        var loadedAssemblyNames = AppDomain.CurrentDomain.GetAssemblies()
            .Select(static assembly => assembly.GetName().FullName)
            .Where(static fullName => !string.IsNullOrWhiteSpace(fullName))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var file in PluginAssemblyFiles.Enumerate(path))
        {
            if (!PluginAssemblyLoader.TryGetManagedAssemblyName(file, out var assemblyName))
                continue;

            if (assemblyName is { Name: { } name, Version: { } version })
                _pluginAssemblies.TryAdd(name, version);

            if (assemblyName.FullName is { } fullName && loadedAssemblyNames.Contains(fullName))
                continue;

            try
            {
                assemblies.Add(Assembly.LoadFrom(file));
                if (assemblyName.FullName is { } loadedFullName)
                    loadedAssemblyNames.Add(loadedFullName);
            }
            catch (Exception ex)
            {
                ContainerLocator.Container?.Resolve<ILogger>()
                    .Warning($"Skipping plugin assembly '{Path.GetFileName(file)}': {ex.Message}", ex);
            }
        }

        var added = new List<IOneWareModule>();
        foreach (var assembly in assemblies) added.AddRange(_moduleCatalog.AddModulesFromAssembly(assembly));

        foreach (var module in added)
            ContainerLocator.Container?.Resolve<ILogger>()
                .Log($"Module '{module.Id}' loaded");

        return added;
    }

}
