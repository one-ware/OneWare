using System;
using System.Collections.ObjectModel;
using System.Text;
using System.Threading;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Svg.Skia;
using CommunityToolkit.Mvvm.ComponentModel;
using DynamicData;
using Microsoft.Extensions.Logging;
using OneWare.Essentials.Enums;
using OneWare.Essentials.Helpers;
using OneWare.Essentials.Models;
using OneWare.Essentials.PackageManager;
using OneWare.Essentials.PackageManager.Compatibility;
using OneWare.Essentials.Services;
using OneWare.PackageManager.Installers;
using OneWare.PackageManager.Models;

namespace OneWare.PackageManager.Services;

public class PackageService : ObservableObject, IPackageService, IDisposable
{
    private readonly ICompositeServiceProvider _compositeServiceProvider;
    private readonly IPackageCatalog _catalog;
    private readonly IPackageDownloader _downloader;
    private readonly IHttpService _httpService;
    private readonly ILogger _logger;
    private readonly ISettingsService _settingsService;
    private readonly IApplicationStateService _applicationStateService;
    private readonly IPackageStateStore _stateStore;
    private readonly IPackageInstaller _defaultInstaller;
    private readonly IPaths _paths;
    private readonly Dictionary<string, Type> _installersByType = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Task<PackageInstallResult>> _activeInstalls = new();
    private readonly Dictionary<string, CancellationTokenSource> _installCancellation = new();
    // Set before an install starts, the install task is only registered once it awaits for the first time
    private readonly HashSet<string> _installing = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string[]> _repositoryUrls = [];
    
    private const string StagingFolderName = ".staging";

    // Changes with every install and removal, see RefreshInternalAsync
    private int _installedRevision;

    private bool _disposed;

    // Package source settings used by the last refresh, see OnSettingsSaved.
    private volatile string? _loadedSourcesSignature;
    private Task<bool>? _currentRefreshTask;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    public PackageService(IPackageCatalog catalog, IPackageDownloader downloader, IPackageStateStore stateStore,
        ISettingsService settingsService, ILogger logger, IApplicationStateService applicationStateService,
        IHttpService httpService, IPaths paths, ICompositeServiceProvider compositeServiceProvider, GenericPackageInstaller genericPackageInstaller)
    {
        _catalog = catalog;
        _downloader = downloader;
        _stateStore = stateStore;
        _settingsService = settingsService;
        _logger = logger;
        _applicationStateService = applicationStateService;
        _httpService = httpService;
        _paths = paths;
        _defaultInstaller = genericPackageInstaller;
        _compositeServiceProvider = compositeServiceProvider;

        _settingsService.Saved += OnSettingsSaved;
    }

    public bool IsUpdating
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public bool IsLoaded
    {
        get;
        private set => SetProperty(ref field, value);
    }

    private readonly Dictionary<string, PackageState> _packages = new();

    public IReadOnlyDictionary<string, IPackageState> Packages =>
        _packages.ToDictionary(
            kvp => kvp.Key,
            kvp => (IPackageState)kvp.Value);

    public event EventHandler? PackagesUpdated;
    public event EventHandler<PackageProgressEventArgs>? PackageProgress;

    public void Dispose()
    {
        if (_disposed) 
            return;
        
        _disposed = true;
        PackagesUpdated = null; 
        PackageProgress = null; 
        
        foreach (var cts in _installCancellation.Values.ToArray())
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // already completed and disposed by the owning install task
            }
        }

        _installCancellation.Clear();
        _activeInstalls.Clear();
        _currentRefreshTask = null;

        _settingsService.Saved -= OnSettingsSaved;
    }

    public void RegisterPackage(Package package)
    {
        _catalog.RegisterStandalone(package);
        if (package.Id == null) return;

        if (_packages.TryGetValue(package.Id, out var state))
        {
            state.Package = package;
            state.InstalledVersion =
                package.Versions?.FirstOrDefault(x => x.Version == state.InstalledVersion?.Version);
            UpdateStatus(state);
        }
        else
        {
            _packages[package.Id] = new PackageState(package);
            UpdateStatus(_packages[package.Id]);
        }

        PackagesUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void RegisterPackageRepository(string url)
    {
        _repositoryUrls.Add([url]);
    }

    public void RegisterPackageRepositoryWithFallback(string[] urls)
    {
        _repositoryUrls.Add(urls);
    }

    public void RegisterInstaller<T>(string packageType) where T : IPackageInstaller
    {
        if (string.IsNullOrWhiteSpace(packageType))
            throw new ArgumentException("Package type is required.", nameof(packageType));

        _installersByType[packageType] = typeof(T);
    }

    public void CancelInstall(string packageId)
    {
        if (string.IsNullOrWhiteSpace(packageId)) return;
        if (_installCancellation.TryGetValue(packageId, out var cts))
            cts.Cancel();
    }

    public async Task<bool> RefreshAsync(bool force = false)
    {
        try
        {
            // Join an already running refresh unless the caller requires one that uses the current settings
            if (!force && _currentRefreshTask is { IsCompleted: false } pending)
            {
                return await pending;
            }

            // Serialize refreshes, a forced refresh must not run in parallel with an outdated one
            await _refreshLock.WaitAsync();
            try
            {
                var refreshTask = RefreshInternalAsync();
                _currentRefreshTask = refreshTask;
                return await refreshTask;
            }
            finally
            {
                _refreshLock.Release();
            }
        }
        catch (Exception e)
        {
            _logger.Error(e.Message, e);
            return false;
        }
    }

    public Task<PackageInstallResult> InstallAsync(Package package, PackageVersion? version = null,
        bool includePrerelease = false, bool ignoreCompatibility = false)
    {
        return InstallAsync(package, version, includePrerelease, ignoreCompatibility, CancellationToken.None);
    }

    public Task<PackageInstallResult> InstallAsync(string packageId, PackageVersion? version = null,
        bool includePrerelease = false, bool ignoreCompatibility = false)
    {
        return InstallAsync(packageId, version, includePrerelease, ignoreCompatibility, CancellationToken.None);
    }

    public Task<PackageInstallResult> UpdateAsync(string packageId, PackageVersion? version = null,
        bool includePrerelease = false, bool ignoreCompatibility = false)
    {
        return UpdateAsync(packageId, version, includePrerelease, ignoreCompatibility, CancellationToken.None);
    }

    public async Task<PackageInstallResult> InstallAsync(Package package, PackageVersion? version,
        bool includePrerelease, bool ignoreCompatibility, CancellationToken cancellationToken)
    {
        if (package.Id == null)
            return new PackageInstallResult { Status = PackageInstallResultReason.NotFound };

        if (!_packages.ContainsKey(package.Id)) RegisterPackage(package);

        return await InstallAsync(package.Id, version, includePrerelease, ignoreCompatibility, cancellationToken);
    }

    public async Task<PackageInstallResult> InstallAsync(string packageId, PackageVersion? version,
        bool includePrerelease, bool ignoreCompatibility, CancellationToken cancellationToken)
    {
        if (!_packages.TryGetValue(packageId, out var state))
            return new PackageInstallResult { Status = PackageInstallResultReason.NotFound };

        if (_activeInstalls.TryGetValue(packageId, out var active))
        {
            if (cancellationToken.CanBeCanceled && _installCancellation.TryGetValue(packageId, out var existingCts))
                cancellationToken.Register(() => existingCts.Cancel());
            return await active;
        }

        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _installCancellation[packageId] = cts;

        _installing.Add(packageId);
        var installTask = InstallInternalAsync(state, version, includePrerelease, ignoreCompatibility, cts.Token);
        _activeInstalls[packageId] = installTask;

        try
        {
            return await installTask;
        }
        finally
        {
            _installing.Remove(packageId);
            _activeInstalls.Remove(packageId);
            _installCancellation.Remove(packageId);
            cts.Dispose();
        }
    }

    public async Task<PackageInstallResult> UpdateAsync(string packageId, PackageVersion? version,
        bool includePrerelease, bool ignoreCompatibility, CancellationToken cancellationToken)
    {
        if (!_packages.TryGetValue(packageId, out var state))
            return new PackageInstallResult { Status = PackageInstallResultReason.NotFound };

        if (_activeInstalls.TryGetValue(packageId, out var active))
        {
            if (cancellationToken.CanBeCanceled && _installCancellation.TryGetValue(packageId, out var existingCts))
                cancellationToken.Register(() => existingCts.Cancel());
            return await active;
        }

        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _installCancellation[packageId] = cts;

        _installing.Add(packageId);
        var updateTask = UpdateInternalAsync(state, version, includePrerelease, ignoreCompatibility, cts.Token);
        _activeInstalls[packageId] = updateTask;

        try
        {
            return await updateTask;
        }
        finally
        {
            _installing.Remove(packageId);
            _activeInstalls.Remove(packageId);
            _installCancellation.Remove(packageId);
            cts.Dispose();
        }
    }

    public async Task<bool> RemoveAsync(string packageId)
    {
        if (!_packages.TryGetValue(packageId, out var state)) return false;
        if (state.InstalledVersion == null) return true;
        if (!await RemoveInstalledAsync(state)) return false;

        // A package that no repository offers anymore only existed as a stub for its installation.
        // Once it is removed there is nothing left to show or install, so it is dropped entirely.
        if (!_catalog.Manifests.ContainsKey(packageId) && _packages.Remove(packageId))
            PackagesUpdated?.Invoke(this, EventArgs.Empty);

        return true;
    }

    private async Task<bool> RemoveInstalledAsync(PackageState state)
    {
        var installer = ResolveInstaller(state.Package);

        var extractionPath = installer.GetExtractionPath(state.Package, _paths);

        var version = state.InstalledVersion!;
        var target = installer.SelectTarget(state.Package, version) ?? new PackageTarget { Target = "all" };

        var context = new PackageInstallContext(state.Package, version, target, extractionPath,
            new Progress<float>(_ => { }));

        try
        {
            await installer.PrepareRemoveAsync(context);
            await Task.Run(() =>
            {
                if (Directory.Exists(context.ExtractionPath))
                    Directory.Delete(context.ExtractionPath, true);
            });

            var result = await installer.RemoveAsync(context);
            state.InstalledVersion = null;
            state.InstalledVersionWarningText = null;
            state.Status = result.Status;
            state.Progress = 0;
            state.IsIndeterminate = false;

            await SaveInstalledPackagesAsync();
            return true;
        }
        catch (Exception e)
        {
            _logger.Error(e.Message, e);
            UpdateStatus(state);
            return false;
        }
    }

    public Task<CompatibilityReport> CheckCompatibilityAsync(string packageId, PackageVersion version)
    {
        if (!_packages.TryGetValue(packageId, out var state))
            return Task.FromResult(new CompatibilityReport(false));

        var installer = ResolveInstaller(state.Package);

        return installer.CheckCompatibilityAsync(state.Package, version);
    }

    public PackageDependencyPlan ResolveDependencies(string packageId, PackageVersion version)
    {
        if (!_packages.TryGetValue(packageId, out var state)) return PackageDependencyPlan.Empty;

        return ResolveDependencies(state, version);
    }

    public IReadOnlyList<IPackageState> GetInstalledDependents(string packageId)
    {
        return _packages.Values
            .Where(x => x.Package.Id != packageId && x.InstalledVersion?.Dependencies is { } dependencies &&
                        dependencies.Any(d => string.Equals(d.Id, packageId, StringComparison.OrdinalIgnoreCase)))
            .Cast<IPackageState>()
            .ToList();
    }

    private PackageDependencyPlan ResolveDependencies(PackageState state, PackageVersion version)
    {
        if (version.Dependencies is not { Length: > 0 }) return PackageDependencyPlan.Empty;

        var toInstall = new List<PackageDependencyInstall>();
        var unresolved = new List<PackageDependency>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (state.Package.Id != null) visited.Add(state.Package.Id);

        CollectDependencies(version, toInstall, unresolved, visited);

        return new PackageDependencyPlan(toInstall, unresolved);
    }

    private void CollectDependencies(PackageVersion version, List<PackageDependencyInstall> toInstall,
        List<PackageDependency> unresolved, HashSet<string> visited)
    {
        foreach (var dependency in version.Dependencies ?? [])
        {
            // Dependency cycles and packages that are installed right now (e.g. the package that requested
            // this dependency) must not be installed again
            if (dependency.Id == null || !visited.Add(dependency.Id) || _installing.Contains(dependency.Id))
                continue;

            if (!_packages.TryGetValue(dependency.Id, out var dependencyState))
            {
                unresolved.Add(dependency);
                continue;
            }

            if (dependency.IsSatisfiedBy(dependencyState.InstalledVersion?.Version)) continue;

            var candidates = dependencyState.Package.Versions?
                .Where(x => x.IsSupportedByStudio() && dependency.IsSatisfiedBy(x.Version))
                .ToList() ?? [];

            // Prefer stable versions, a prerelease is only used when it is the only one that satisfies the dependency
            var selected = candidates.LastOrDefault(x => !x.IsPrerelease) ?? candidates.LastOrDefault();
            if (selected == null)
            {
                unresolved.Add(dependency);
                continue;
            }

            CollectDependencies(selected, toInstall, unresolved, visited);
            toInstall.Add(new PackageDependencyInstall(dependencyState, selected));
        }
    }

    private async Task<PackageInstallResult?> InstallDependenciesAsync(PackageState state, PackageVersion version,
        bool ignoreCompatibility, CancellationToken cancellationToken)
    {
        var plan = ResolveDependencies(state, version);

        if (!plan.CanInstall)
        {
            _logger.Error(
                $"Cannot install {state.Package.Id} {version.Version}, missing dependencies: {string.Join(", ", plan.Unresolved.Select(x => $"{x.Id} {x.MinVersion}"))}");
            return new PackageInstallResult { Status = PackageInstallResultReason.MissingDependency };
        }

        foreach (var dependency in plan.ToInstall)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var result = await InstallAsync(dependency.State.Package.Id!, dependency.Version,
                dependency.Version.IsPrerelease, ignoreCompatibility, cancellationToken);

            if (result.Status is PackageInstallResultReason.Installed or PackageInstallResultReason.AlreadyInstalled)
                continue;

            _logger.Error(
                $"Cannot install {state.Package.Id} {version.Version}, installing dependency {dependency.State.Package.Id} {dependency.Version.Version} failed: {result.Status}");
            return new PackageInstallResult
            {
                Status = PackageInstallResultReason.MissingDependency,
                CompatibilityRecord = result.CompatibilityRecord
            };
        }

        return null;
    }

    public async Task<string?> DownloadLicenseAsync(Package package)
    {
        var url = package.Tabs?.FirstOrDefault(x => x.Title == "License")?.ContentUrl;
        if (url == null) return null;

        return await _httpService.DownloadTextAsync(url);
    }

    public async Task<IImage?> DownloadPackageIconAsync(Package package)
    {
        if (!string.IsNullOrWhiteSpace(package.Icon))
            return CreateImageFromBase64(package.Icon, package.Id);

        if (package.IconUrl == null) return null;

        return await _httpService.DownloadImageAsync(package.IconUrl, true);
    }

    private IImage? CreateImageFromBase64(string icon, string? packageId)
    {
        try
        {
            var base64 = icon.Trim();
            var mediaType = string.Empty;

            if (base64.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                var separatorIndex = base64.IndexOf(',');
                if (separatorIndex < 0)
                {
                    _logger.Warning($"Invalid embedded icon data URI for package {packageId}.");
                    return null;
                }

                mediaType = base64[..separatorIndex];
                base64 = base64[(separatorIndex + 1)..];
            }

            var bytes = Convert.FromBase64String(base64);
            using var stream = new MemoryStream(bytes);

            if (IsSvgIcon(bytes, mediaType))
            {
                var svg = SvgSource.LoadFromStream(stream);
                return svg is null
                    ? null
                    : new SvgImage
                    {
                        Source = svg
                    };
            }

            return new Bitmap(stream);
        }
        catch (FormatException e)
        {
            _logger.Warning($"Invalid embedded icon base64 for package {packageId}: {e.Message}");
        }
        catch (ArgumentException e)
        {
            _logger.Warning($"Invalid embedded icon for package {packageId}: {e.Message}");
        }
        catch (NotSupportedException e)
        {
            _logger.Warning($"Unsupported embedded icon for package {packageId}: {e.Message}");
        }

        return null;
    }

    private static bool IsSvgIcon(byte[] bytes, string mediaType)
    {
        if (mediaType.Contains("svg", StringComparison.OrdinalIgnoreCase)) return true;

        var prefix = Encoding.UTF8.GetString(bytes.AsSpan(0, Math.Min(bytes.Length, 512)));
        return prefix.Contains("<svg", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<bool> RefreshInternalAsync()
    {
        await WaitForInstallsAsync();

        IsUpdating = true;
        var result = true;

        try
        {
            var customRepositories = _settingsService
                .GetSettingValue<ObservableCollection<string>>("PackageManager_Sources")
                .Select(item => new[] { item })
                .ToList();

            var onlyCustomSources = _settingsService.GetSettingValue<bool>("PackageManager_OnlyCustomSources");
            _loadedSourcesSignature = GetSourcesSignature();
            var allRepos = onlyCustomSources
                ? customRepositories
                : _repositoryUrls.Concat(customRepositories).ToList();

            result = await _catalog.RefreshAsync(allRepos);

            // Something may be installed while the repositories load. Its record has to be part of the new state.
            IReadOnlyDictionary<string, InstalledPackage> installed;
            int installedRevision;
            do
            {
                await WaitForInstallsAsync();
                installedRevision = _installedRevision;
                installed = await _stateStore.LoadAsync();
            } while (_activeInstalls.Count > 0 || installedRevision != _installedRevision);

            var nextStates = new Dictionary<string, PackageState>();

            foreach (var (id, manifest) in _catalog.Manifests)
                nextStates[id] = new PackageState(manifest);

            foreach (var installedPackage in installed.Values)
            {
                if (!nextStates.TryGetValue(installedPackage.Id, out var state))
                {
                    var stub = new Package
                    {
                        Id = installedPackage.Id,
                        Type = installedPackage.Type,
                        Name = installedPackage.Name,
                        Category = installedPackage.Category,
                        Versions =
                        [
                            new PackageVersion
                            {
                                Version = installedPackage.InstalledVersion
                            }
                        ],
                        Description = installedPackage.Description,
                        License = installedPackage.License
                    };
                    state = new PackageState(stub);
                    nextStates[installedPackage.Id] = state;
                }

                var installedVersion =
                    state.Package.Versions?.FirstOrDefault(x => x.Version == installedPackage.InstalledVersion);

                if (installedVersion == null)
                {
                    var newVersion = new PackageVersion { Version = installedPackage.InstalledVersion };

                    state.Package.Versions =
                        new[] { newVersion }.Concat(state.Package.Versions ?? Enumerable.Empty<PackageVersion>())
                            .ToArray();

                    installedVersion = newVersion;
                }

                state.InstalledVersion = installedVersion;
            }

            _packages.Clear();
            foreach (var (id, state) in nextStates)
            {
                UpdateStatus(state);
                _packages[id] = state;
            }

            PackagesUpdated?.Invoke(this, EventArgs.Empty);
            IsLoaded = true;
        }
        catch (Exception e)
        {
            _logger.Error(e.Message, e);
            result = false;
        }
        finally
        {
            IsUpdating = false;
        }

        return result;
    }

    private async Task WaitForInstallsAsync()
    {
        var activeInstallTasks = _activeInstalls.Select(x => x.Value).ToArray();
        // Failed and cancelled installs are reported by the one that started them
        if (activeInstallTasks.Length != 0)
            await ((Task)Task.WhenAll(activeInstallTasks)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing |
                                                                  ConfigureAwaitOptions.ContinueOnCapturedContext);
    }

    private async Task<PackageInstallResult> InstallInternalAsync(PackageState state, PackageVersion? version,
        bool includePrerelease, bool ignoreCompatibility, CancellationToken cancellationToken)
    {
        var selectedVersion = ResolveVersion(state, version, includePrerelease);
        if (selectedVersion == null)
            return new PackageInstallResult { Status = PackageInstallResultReason.NotFound };

        if (state.Status is PackageStatus.Installed or PackageStatus.NeedRestart &&
            state.InstalledVersion?.Version == selectedVersion.Version)
            return new PackageInstallResult { Status = PackageInstallResultReason.AlreadyInstalled };

        // Dependencies are installed first, a plugin that extends another plugin is checked against it
        if (await InstallDependenciesAsync(state, selectedVersion, ignoreCompatibility, cancellationToken) is
            { } dependencyFailure)
            return dependencyFailure;

        var installer = ResolveInstaller(state.Package);

        var compatibility = await installer.CheckCompatibilityAsync(state.Package, selectedVersion, cancellationToken);
        if (!compatibility.IsCompatible && !ignoreCompatibility)
        {
            _logger.Error(compatibility.Report ?? "Package is incompatible.");
            return new PackageInstallResult
            {
                Status = PackageInstallResultReason.Incompatible,
                CompatibilityRecord = compatibility
            };
        }

        var target = installer.SelectTarget(state.Package, selectedVersion);
        if (target == null)
        {
            _logger.Warning(
                $"No compatible target found for package {state.Package.Id} version {selectedVersion.Version}");

            return new PackageInstallResult { Status = PackageInstallResultReason.NotFound };
        }

        cancellationToken.ThrowIfCancellationRequested();

        return await DownloadAndInstallAsync(state, selectedVersion, target, installer, compatibility, cancellationToken);
    }

    private async Task<PackageInstallResult> UpdateInternalAsync(PackageState state, PackageVersion? version,
        bool includePrerelease, bool ignoreCompatibility, CancellationToken cancellationToken)
    {
        var selectedVersion = ResolveVersion(state, version, includePrerelease);
        if (selectedVersion == null)
            return new PackageInstallResult { Status = PackageInstallResultReason.NotFound };

        // Replaces the installed version once the new one is downloaded and checked
        return await InstallInternalAsync(state, selectedVersion, includePrerelease, ignoreCompatibility, cancellationToken);
    }

    private async Task<PackageInstallResult> DownloadAndInstallAsync(PackageState state, PackageVersion version,
        PackageTarget target, IPackageInstaller installer, CompatibilityReport compatibility,
        CancellationToken cancellationToken)
    {
        var stateHandle =
            _applicationStateService.AddState($"Downloading {state.Package.Id}...", AppState.Loading);
        var previousStatus = state.Status;

        // Next to the final directories, so it is on the same drive. Not inside of them, because every directory
        // in there is loaded as a plugin at startup.
        var stagingPath = Path.Combine(_paths.PackagesDirectory, StagingFolderName, state.Package.Id!);
        string? incompletePath = null;

        try
        {
            state.Status = PackageStatus.Installing;
            await DeleteDirectoryAsync(stagingPath);

            var progress = new Progress<float>(value =>
            {
                state.Progress = value;
                if (value < 1)
                {
                    stateHandle.StatusMessage = $"Downloading {state.Package.Id} {(int)(value * 100)}%";
                    state.IsIndeterminate = false;
                }
                else
                {
                    stateHandle.StatusMessage = $"Extracting {state.Package.Id}...";
                    state.IsIndeterminate = true;
                }

                PackageProgress?.Invoke(this,
                    new PackageProgressEventArgs(state.Package.Id!, state.Status, state.Progress,
                        state.IsIndeterminate));
            });

            var extractionPath = installer.GetExtractionPath(state.Package, _paths);
            var url = target.Url ??
                      $"{state.Package.SourceUrl?.TrimEnd('/')}/{version.Version}/{state.Package.Id}_{version.Version}_{target.Target}.zip";

            var success = await _downloader.DownloadAndExtractAsync(url, stagingPath, target.IsArchive, progress,
                cancellationToken);

            if (!success)
            {
                RestoreStatus();
                return new PackageInstallResult { Status = PackageInstallResultReason.ErrorDownloading };
            }

            PlatformHelper.ChmodFolder(stagingPath);
            cancellationToken.ThrowIfCancellationRequested();

            // The new version is complete, only now the old one goes. Removing it also stops processes that
            // still use its files.
            if (state.InstalledVersion != null && !await RemoveInstalledAsync(state))
                return new PackageInstallResult { Status = PackageInstallResultReason.ErrorDownloading };

            state.Status = PackageStatus.Installing;
            incompletePath = extractionPath;
            await DeleteDirectoryAsync(extractionPath);
            await MoveDirectoryAsync(stagingPath, extractionPath);

            var result = await installer.InstallAsync(new PackageInstallContext(state.Package, version, target,
                extractionPath, progress), CancellationToken.None);

            incompletePath = null;
            state.InstalledVersion = version;
            state.InstalledVersionWarningText = result.InstalledVersionWarningText;
            state.Status = result.Status;
            state.Progress = 0;
            UpdateStatus(state);

            await SaveInstalledPackagesAsync();

            return new PackageInstallResult
            {
                Status = result.Status is PackageStatus.Installed or PackageStatus.NeedRestart
                    ? PackageInstallResultReason.Installed
                    : PackageInstallResultReason.ErrorDownloading,
                CompatibilityRecord = compatibility
            };
        }
        catch (OperationCanceledException)
        {
            RestoreStatus();
            return new PackageInstallResult { Status = PackageInstallResultReason.ErrorDownloading };
        }
        catch (Exception e)
        {
            _logger.Error(e.Message, e);
            RestoreStatus();
            return new PackageInstallResult { Status = PackageInstallResultReason.ErrorDownloading };
        }
        finally
        {
            _applicationStateService.RemoveState(stateHandle);
            state.IsIndeterminate = false;

            await TryDeleteDirectoryAsync(stagingPath);
            // A half installed plugin would fail at every start
            if (incompletePath != null) await TryDeleteDirectoryAsync(incompletePath);
        }

        void RestoreStatus()
        {
            state.Progress = 0;
            if (previousStatus == PackageStatus.NeedRestart) state.Status = previousStatus;
            else UpdateStatus(state);
        }
    }

    private static Task DeleteDirectoryAsync(string path)
    {
        return Task.Run(() =>
        {
            if (Directory.Exists(path)) Directory.Delete(path, true);
        });
    }

    private async Task TryDeleteDirectoryAsync(string path)
    {
        try
        {
            await DeleteDirectoryAsync(path);
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Could not delete {Path}", path);
        }
    }

    private static Task MoveDirectoryAsync(string source, string destination)
    {
        return Task.Run(async () =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

            // Virus scanners keep new files open for a moment
            for (var attempt = 0; attempt < 10; attempt++)
                try
                {
                    Directory.Move(source, destination);
                    return;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    await Task.Delay(200);
                }

            // Also covers a destination on another drive
            PlatformHelper.CopyDirectory(source, destination);
        });
    }
    
    private void OnSettingsSaved(object? sender, EventArgs e)
    {
        // Settings are saved for many unrelated reasons (e.g. on every OneWare Cloud token refresh), so only
        // reload the package sources when the source settings changed since the last refresh. Before the
        // first refresh there is nothing to update, the startup refresh reads the current settings anyway.
        var loaded = _loadedSourcesSignature;
        if (loaded == null || loaded == GetSourcesSignature()) return;

        // A refresh that is already running may still use the old sources.
        _ = RefreshAsync(true);
    }

    private string GetSourcesSignature()
    {
        var sources = _settingsService.GetSettingValue<ObservableCollection<string>>("PackageManager_Sources");
        var onlyCustomSources = _settingsService.GetSettingValue<bool>("PackageManager_OnlyCustomSources");
        return $"{onlyCustomSources}\n{string.Join('\n', sources ?? [])}";
    }

    private void UpdateStatus(PackageState state)
    {
        if (state.Status == PackageStatus.NeedRestart) return;

        var hasInstalled = SemanticVersion.TryParse(state.InstalledVersion?.Version, out var installedVersion);

        // Installed packages only see updates on their own channel: a newer prerelease is only an update
        // when a prerelease is installed. Packages that are not installed stay available even if every
        // version is a prerelease.
        var target = state.ResolveTargetVersion(state.InstalledVersion == null);
        var hasTarget = SemanticVersion.TryParse(target?.Version, out var targetVersion);

        // An installed package stays removable even when its version string cannot be parsed or the
        // package disappeared from every repository, otherwise it can never be uninstalled again.
        if (!hasInstalled && state.InstalledVersion != null)
        {
            state.Status = PackageStatus.Installed;
            return;
        }

        if (hasInstalled && hasTarget && targetVersion > installedVersion)
            state.Status = target!.IsPrerelease
                ? PackageStatus.UpdateAvailablePrerelease
                : PackageStatus.UpdateAvailable;
        else if (hasInstalled)
            state.Status = PackageStatus.Installed;
        else if (hasTarget)
            state.Status = PackageStatus.Available;
        else
            state.Status = PackageStatus.Unavailable;
    }

    /// <summary>
    /// Picks the newest version this Studio build can actually run. Versions that require a newer
    /// Studio are skipped, so an outdated Studio is never updated to a plugin it cannot load.
    /// </summary>
    private PackageVersion? ResolveVersion(PackageState state, PackageVersion? version, bool includePrerelease)
    {
        if (version != null) return version;

        return state.Package.Versions?
            .LastOrDefault(x => (includePrerelease || !x.IsPrerelease) && x.IsSupportedByStudio());
    }

    private IPackageInstaller ResolveInstaller(Package package)
    {
        if (string.IsNullOrWhiteSpace(package.Type)) return _defaultInstaller;

        var installerType = _installersByType.GetValueOrDefault(package.Type);

        if (installerType == null) return _defaultInstaller;
        
        return (_compositeServiceProvider.Resolve(installerType) as IPackageInstaller) ?? _defaultInstaller;
    }

    private async Task SaveInstalledPackagesAsync()
    {
        var installedPackages = _packages.Values
            .Where(x => x.InstalledVersion is not null)
            .Select(x => new InstalledPackage(x.Package.Id!, x.Package.Type!, x.Package.Name!,
                x.Package.Category, x.Package.Description, x.Package.License,
                x.InstalledVersion!.Version!))
            .ToArray();

        _installedRevision++;
        await _stateStore.SaveAsync(installedPackages);
    }
}
