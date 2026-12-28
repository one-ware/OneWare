using System;
using System.IO;
using OneWare.Essentials.Enums;
using OneWare.Essentials.PackageManager;
using OneWare.Essentials.PackageManager.Compatibility;
using OneWare.Essentials.Services;

namespace OneWare.PackageManager.Installers;

public class PluginPackageInstaller : PackageInstallerBase
{
    private readonly IHttpService _httpService;
    private readonly IPluginService _pluginService;
    private readonly HashSet<string> _restartRequired = new();

    public PluginPackageInstaller(IHttpService httpService, IPluginService pluginService)
    {
        _httpService = httpService;
        _pluginService = pluginService;
    }
    
    public override string GetExtractionPath(Package package, IPaths paths)
    {
        if (package.Id == null) throw new InvalidOperationException("Package Id is required.");
        return Path.Combine(paths.PluginsDirectory, package.Id);
    }

    public override async Task<CompatibilityReport> CheckCompatibilityAsync(Package package, PackageVersion version,
        CancellationToken cancellationToken = default)
    {
        if (version.ManifestUrl != null || package.SourceUrl != null)
        {
            var manifestUrl = version.ManifestUrl ??
                              $"{package.SourceUrl!.TrimEnd('/')}/{version.Version}/{PluginManifest.FileName}";
            var manifest = await _httpService.DownloadTextAsync(manifestUrl, cancellationToken: cancellationToken);
            
            // If download fails (network error), skip compatibility check and assume compatible
            // This allows offline usage without showing errors
            if (manifest == null)
            {
                return new CompatibilityReport(true);
            }
            
            var report = PluginCompatibilityChecker.CheckCompatibility(manifest, _pluginService.PluginAssemblies);

            // A plugin that extends another plugin requires its assemblies. While that plugin is not loaded,
            // the check cannot pass yet. Installing installs the dependency first, so the check passes then.
            if (!report.IsCompatible && report.Issues.Count > 0 &&
                report.Issues.All(x => x.Kind == CompatibilityRecordKind.MissingDependency) &&
                HasDependencyThatIsNotLoaded(version))
                return new CompatibilityReport(true, report.Issues);

            return report;
        }

        // No manifest URL means no specific requirements - assume compatible
        return new CompatibilityReport(true);
    }

    private bool HasDependencyThatIsNotLoaded(PackageVersion version)
    {
        return version.Dependencies?.Any(dependency => dependency.Id != null &&
                                                       !_pluginService.InstalledPlugins.Any(plugin =>
                                                           plugin.IsCompatible && string.Equals(plugin.Id,
                                                               dependency.Id, StringComparison.OrdinalIgnoreCase)))
               ?? false;
    }

    public override Task<PackageInstallerResult> InstallAsync(PackageInstallContext context,
        CancellationToken cancellationToken = default)
    {
        if (context.Package.Id != null && _restartRequired.Contains(context.Package.Id))
        {
            return Task.FromResult(new PackageInstallerResult(PackageStatus.NeedRestart));
        }

        // A development build given with --modules already runs. The installed version is used without --modules.
        if (_pluginService.InstalledPlugins.Any(x => x.IsCompatible &&
                                                     string.Equals(x.Id, context.Package.Id, StringComparison.OrdinalIgnoreCase)))
            return Task.FromResult(new PackageInstallerResult(PackageStatus.Installed));

        var plugin = _pluginService.AddPlugin(context.ExtractionPath);
        var warning = plugin != null && !plugin.IsCompatible ? plugin.CompatibilityReport?.Report : null;

        return Task.FromResult(new PackageInstallerResult(PackageStatus.Installed, warning));
    }

    public override Task<PackageInstallerResult> RemoveAsync(PackageInstallContext context,
        CancellationToken cancellationToken = default)
    {
        var id = context.Package.Id;
        if (id == null) return Task.FromResult(new PackageInstallerResult(PackageStatus.Available));

        var plugin = _pluginService.InstalledPlugins.FirstOrDefault(x => x.Id == id);

        if (plugin != null)
        {
            _pluginService.RemovePlugin(plugin);
            if (plugin.IsCompatible)
            {
                _restartRequired.Add(id);
                return Task.FromResult(new PackageInstallerResult(PackageStatus.NeedRestart));
            }
        }

        return Task.FromResult(new PackageInstallerResult(PackageStatus.Available));
    }
}
