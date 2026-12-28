using Microsoft.Extensions.Logging;
using NSubstitute;
using OneWare.Essentials.Enums;
using OneWare.Essentials.Models;
using OneWare.Essentials.PackageManager;
using OneWare.Essentials.PackageManager.Compatibility;
using OneWare.Essentials.Services;
using OneWare.PackageManager.Installers;
using OneWare.PackageManager.Services;
using Xunit;

namespace OneWare.PackageManager.UnitTests;

public class PackageServiceTests
{
    private readonly IPackageCatalog _catalog = Substitute.For<IPackageCatalog>();
    private readonly IPackageDownloader _downloader = Substitute.For<IPackageDownloader>();
    private readonly IPackageStateStore _stateStore = Substitute.For<IPackageStateStore>();
    private readonly ISettingsService _settingsService = Substitute.For<ISettingsService>();
    private readonly IPaths _paths = Substitute.For<IPaths>();
    private readonly ICompositeServiceProvider _serviceProvider = Substitute.For<ICompositeServiceProvider>();
    private readonly PackageService _service;
    private readonly string _nativeToolsDirectory =
        Path.Combine(Path.GetTempPath(), $"test-nativetools-{Guid.NewGuid()}");

    public PackageServiceTests()
    {
        _paths.NativeToolsDirectory.Returns(_nativeToolsDirectory);
        _paths.PackagesDirectory.Returns(_nativeToolsDirectory);
        _paths.SettingsPath.Returns(Path.Combine(_nativeToolsDirectory, "settings.json"));
        _settingsService.GetSettingValue<System.Collections.ObjectModel.ObservableCollection<string>>(
            "PackageManager_Sources").Returns([]);
        _settingsService.GetSettingValue<bool>("PackageManager_OnlyCustomSources").Returns(false);
        _catalog.RefreshAsync(Arg.Any<IEnumerable<string[]>>(), Arg.Any<CancellationToken>()).Returns(true);

        _service = new PackageService(_catalog, _downloader, _stateStore, _settingsService,
            Substitute.For<ILogger>(), Substitute.For<IApplicationStateService>(),
            Substitute.For<IHttpService>(), _paths, _serviceProvider,
            new GenericPackageInstaller());
    }

    /// <summary>
    ///     A package installed from a prerelease version must not look uninstalled just because its
    ///     version string is not a <see cref="Version" />, otherwise it can never be removed again.
    /// </summary>
    [Fact]
    public async Task RefreshAsync_KeepsPrereleaseOnlyPackageRemovable()
    {
        SetInstalled(new InstalledPackage("tsgo", "NativeTool", "tsgo", "Binaries", null, null,
            "7.0.0-dev.20260707.2"));
        _catalog.Manifests.Returns(new Dictionary<string, Package>());

        await _service.RefreshAsync(true);

        var state = _service.Packages["tsgo"];
        Assert.Equal(PackageStatus.Installed, state.Status);
        Assert.Equal("7.0.0-dev.20260707.2", state.InstalledVersion?.Version);
    }

    [Fact]
    public async Task RemoveAsync_DropsPackageThatNoRepositoryOffersAnymore()
    {
        SetInstalled(new InstalledPackage("tsgo", "NativeTool", "tsgo", "Binaries", null, null,
            "7.0.0-dev.20260707.2"));
        _catalog.Manifests.Returns(new Dictionary<string, Package>());

        await _service.RefreshAsync(true);

        var updates = 0;
        _service.PackagesUpdated += (_, _) => updates++;

        Assert.True(await _service.RemoveAsync("tsgo"));
        Assert.False(_service.Packages.ContainsKey("tsgo"));
        Assert.Equal(1, updates);
    }

    [Fact]
    public async Task RemoveAsync_KeepsPackageThatIsStillOffered()
    {
        var package = new Package
        {
            Id = "still-there",
            Type = "NativeTool",
            Name = "Still There",
            Versions = [new PackageVersion { Version = "1.0.0" }]
        };

        SetInstalled(new InstalledPackage("still-there", "NativeTool", "Still There", null, null, null, "1.0.0"));
        _catalog.Manifests.Returns(new Dictionary<string, Package> { ["still-there"] = package });

        await _service.RefreshAsync(true);

        var updates = 0;
        _service.PackagesUpdated += (_, _) => updates++;

        Assert.True(await _service.RemoveAsync("still-there"));
        Assert.True(_service.Packages.ContainsKey("still-there"));
        Assert.Null(_service.Packages["still-there"].InstalledVersion);
        Assert.Equal(0, updates);
    }

    [Theory]
    [InlineData(false, PackageStatus.NeedRestart, "2.0.0", PackageStatus.NeedRestart)]
    [InlineData(true, PackageStatus.NeedRestart, "2.0.0", PackageStatus.NeedRestart)]
    [InlineData(false, PackageStatus.Installed, "2.0.0", PackageStatus.Installed)]
    [InlineData(true, PackageStatus.Installed, "2.0.0", PackageStatus.Installed)]
    [InlineData(false, PackageStatus.Installed, "1.5.0", PackageStatus.UpdateAvailable)]
    [InlineData(true, PackageStatus.Installed, "1.5.0", PackageStatus.UpdateAvailable)]
    public async Task InstallOrUpdateAsync_PreservesInstallerStatusWithoutRebuildingPackages(
        bool update, PackageStatus installerStatus, string version, PackageStatus expectedStatus)
    {
        var target = new PackageTarget { Target = "all", Url = "https://example.invalid/plugin.zip" };
        var package = new Package
        {
            Id = "plugin",
            Type = "Plugin",
            Name = "Plugin",
            Versions =
            [
                new PackageVersion { Version = "1.0.0" },
                new PackageVersion { Version = "1.5.0", Targets = [target] },
                new PackageVersion { Version = "2.0.0", Targets = [target] }
            ]
        };
        var installer = Substitute.For<IPackageInstaller>();
        _serviceProvider.GetService(typeof(IPackageInstaller)).Returns(installer);
        _service.RegisterInstaller<IPackageInstaller>("Plugin");
        installer.GetExtractionPath(package, _paths).Returns(Path.Combine(_nativeToolsDirectory, "plugin"));
        installer.SelectTarget(package, Arg.Any<PackageVersion>()).Returns(target);
        installer.CheckCompatibilityAsync(package, Arg.Any<PackageVersion>(), Arg.Any<CancellationToken>())
            .Returns(new CompatibilityReport(true));
        installer.RemoveAsync(Arg.Any<PackageInstallContext>(), Arg.Any<CancellationToken>())
            .Returns(new PackageInstallerResult(installerStatus));
        installer.InstallAsync(Arg.Any<PackageInstallContext>(), Arg.Any<CancellationToken>())
            .Returns(new PackageInstallerResult(installerStatus));
        SetDownload(true);
        _catalog.Manifests.Returns(new Dictionary<string, Package> { ["plugin"] = package });
        SetInstalled(update
            ? [new InstalledPackage("plugin", "Plugin", "Plugin", null, null, null, "1.0.0")]
            : []);
        await _service.RefreshAsync(true);
        var state = _service.Packages["plugin"];
        var updates = 0;
        _service.PackagesUpdated += (_, _) => updates++;

        try
        {
            var selectedVersion = package.Versions.Single(x => x.Version == version);
            var result = update
                ? await _service.UpdateAsync("plugin", selectedVersion)
                : await _service.InstallAsync("plugin", selectedVersion);

            Assert.Equal(PackageInstallResultReason.Installed, result.Status);
            Assert.Equal(expectedStatus, state.Status);
            Assert.Equal(version, state.InstalledVersion?.Version);
            Assert.Same(state, _service.Packages["plugin"]);
            Assert.Equal(0, updates);
        }
        finally
        {
            if (Directory.Exists(_nativeToolsDirectory))
                Directory.Delete(_nativeToolsDirectory, true);
        }
    }

    /// <summary>
    ///     Prerelease updates are only offered on the prerelease channel, so a stable installation does not
    ///     show up under updates just because a newer prerelease exists.
    /// </summary>
    [Theory]
    [InlineData("1.0.0", PackageStatus.Installed)]
    [InlineData("1.1.0-beta.1", PackageStatus.UpdateAvailablePrerelease)]
    [InlineData(null, PackageStatus.Available)]
    public async Task RefreshAsync_OffersPrereleaseUpdatesOnlyOnPrereleaseChannel(string? installed,
        PackageStatus expected)
    {
        var package = new Package
        {
            Id = "plugin",
            Type = "Plugin",
            Name = "Plugin",
            Versions =
            [
                new PackageVersion { Version = "1.0.0" },
                new PackageVersion { Version = "1.1.0-beta.1", IsPrerelease = true },
                new PackageVersion { Version = "1.1.0-beta.2", IsPrerelease = true }
            ]
        };
        _catalog.Manifests.Returns(new Dictionary<string, Package> { ["plugin"] = package });
        SetInstalled(installed == null
            ? []
            : [new InstalledPackage("plugin", "Plugin", "Plugin", null, null, null, installed)]);

        await _service.RefreshAsync(true);

        Assert.Equal(expected, _service.Packages["plugin"].Status);
    }

    [Fact]
    public async Task RefreshAsync_OffersStableUpdateOnStableChannel()
    {
        var package = new Package
        {
            Id = "plugin",
            Type = "Plugin",
            Name = "Plugin",
            Versions =
            [
                new PackageVersion { Version = "1.0.0" },
                new PackageVersion { Version = "1.1.0" },
                new PackageVersion { Version = "1.2.0-beta.1", IsPrerelease = true }
            ]
        };
        _catalog.Manifests.Returns(new Dictionary<string, Package> { ["plugin"] = package });
        SetInstalled(new InstalledPackage("plugin", "Plugin", "Plugin", null, null, null, "1.0.0"));

        await _service.RefreshAsync(true);

        var state = _service.Packages["plugin"];
        Assert.Equal(PackageStatus.UpdateAvailable, state.Status);
        Assert.Equal("1.1.0", state.ResolveTargetVersion()?.Version);
    }

    [Fact]
    public async Task SettingsSaved_DoesNotRefreshWhenPackageSourcesAreUnchanged()
    {
        SetInstalled();
        _catalog.Manifests.Returns(new Dictionary<string, Package>());
        await _service.RefreshAsync(true);
        _catalog.ClearReceivedCalls();

        _settingsService.Saved += Raise.EventWith(_settingsService, new SaveEventArgs(true));
        await Task.Delay(100);

        await _catalog.DidNotReceive().RefreshAsync(Arg.Any<IEnumerable<string[]>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SettingsSaved_RefreshesWhenPackageSourcesChanged()
    {
        SetInstalled();
        _catalog.Manifests.Returns(new Dictionary<string, Package>());
        await _service.RefreshAsync(true);
        _catalog.ClearReceivedCalls();

        _settingsService.GetSettingValue<System.Collections.ObjectModel.ObservableCollection<string>>(
            "PackageManager_Sources").Returns(["https://example.com/packages.json"]);
        _settingsService.Saved += Raise.EventWith(_settingsService, new SaveEventArgs(true));

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (_catalog.ReceivedCalls().All(x => x.GetMethodInfo().Name != nameof(IPackageCatalog.RefreshAsync)) &&
               DateTime.UtcNow < deadline)
            await Task.Delay(20);

        await _catalog.Received(1).RefreshAsync(
            Arg.Is<IEnumerable<string[]>>(x => x.Any(r => r.Contains("https://example.com/packages.json"))),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateAsync_ReplacesOldVersionOnlyAfterDownload(bool success)
    {
        var target = new PackageTarget { Target = "all", Url = "https://example.invalid/package.zip" };
        var package = new Package
        {
            Id = "package",
            Type = "Generic",
            Name = "Package",
            Versions =
            [
                new PackageVersion { Version = "1.0.0", Targets = [target] },
                new PackageVersion { Version = "2.0.0", Targets = [target] }
            ]
        };
        var directory = Path.Combine(_nativeToolsDirectory, "package");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "old.txt"), "");
        _catalog.Manifests.Returns(new Dictionary<string, Package> { ["package"] = package });
        SetInstalled(new InstalledPackage("package", "Generic", "Package", null, null, null, "1.0.0"));
        SetDownload(success);

        try
        {
            await _service.RefreshAsync(true);
            var result = await _service.UpdateAsync("package");

            var state = _service.Packages["package"];
            Assert.Equal(success ? "2.0.0" : "1.0.0", state.InstalledVersion?.Version);
            Assert.Equal(success ? PackageStatus.Installed : PackageStatus.UpdateAvailable, state.Status);
            Assert.Equal(success, result.Status == PackageInstallResultReason.Installed);
            Assert.Equal([success ? "new.txt" : "old.txt"],
                Directory.GetFiles(directory).Select(x => Path.GetFileName(x)));
            Assert.Empty(Directory.GetDirectories(Path.Combine(_nativeToolsDirectory, ".staging")));
        }
        finally
        {
            Directory.Delete(_nativeToolsDirectory, true);
        }
    }

    [Fact]
    public async Task InstallAsync_LeavesNoFolderBehindWhenDownloadFails()
    {
        var target = new PackageTarget { Target = "all", Url = "https://example.invalid/package.zip" };
        SetInstalled();
        SetDownload(false);
        _catalog.Manifests.Returns(new Dictionary<string, Package>
        {
            ["package"] = new()
            {
                Id = "package", Type = "Generic", Versions = [new PackageVersion { Version = "1.0.0", Targets = [target] }]
            }
        });
        await _service.RefreshAsync(true);

        await _service.InstallAsync("package");

        Assert.Equal(PackageStatus.Available, _service.Packages["package"].Status);
        Assert.False(Directory.Exists(Path.Combine(_nativeToolsDirectory, "package")));
        Directory.Delete(_nativeToolsDirectory, true);
    }

    [Fact]
    public async Task RefreshAsync_KeepsPackageThatWasInstalledMeanwhile()
    {
        var target = new PackageTarget { Target = "all", Url = "https://example.invalid/package.zip" };
        var installed = new Dictionary<string, InstalledPackage>();
        _stateStore.LoadAsync().Returns(_ => new Dictionary<string, InstalledPackage>(installed));
        _stateStore.When(x => x.SaveAsync(Arg.Any<IEnumerable<InstalledPackage>>(), Arg.Any<CancellationToken>()))
            .Do(x => installed = x.Arg<IEnumerable<InstalledPackage>>().ToDictionary(y => y.Id));
        _catalog.Manifests.Returns(new Dictionary<string, Package>
        {
            ["package"] = new()
            {
                Id = "package", Type = "Generic", Name = "Package",
                Versions = [new PackageVersion { Version = "1.0.0", Targets = [target] }]
            }
        });
        SetDownload(true);
        await _service.RefreshAsync(true);

        var catalog = new TaskCompletionSource<bool>();
        _catalog.RefreshAsync(Arg.Any<IEnumerable<string[]>>(), Arg.Any<CancellationToken>()).Returns(catalog.Task);
        var refresh = _service.RefreshAsync(true);
        var install = _service.InstallAsync("package");
        catalog.SetResult(true);
        await Task.WhenAll(refresh, install);

        Assert.Equal("1.0.0", _service.Packages["package"].InstalledVersion?.Version);
        Directory.Delete(_nativeToolsDirectory, true);
    }

    private void SetDownload(bool success)
    {
        _downloader.DownloadAndExtractAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(),
                Arg.Any<IProgress<float>>(), Arg.Any<CancellationToken>())
            .Returns(x =>
            {
                Directory.CreateDirectory(x.ArgAt<string>(1));
                File.WriteAllText(Path.Combine(x.ArgAt<string>(1), "new.txt"), "");
                return success;
            });
    }

    private void SetInstalled(params InstalledPackage[] packages)
    {
        _stateStore.LoadAsync().Returns(packages.ToDictionary(x => x.Id));
    }
}
