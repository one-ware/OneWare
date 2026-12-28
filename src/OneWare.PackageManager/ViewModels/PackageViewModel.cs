using System.Collections.ObjectModel;
using System.Reflection;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DynamicData;
using DynamicData.Binding;
using Microsoft.Extensions.Logging;
using OneWare.Essentials.Enums;
using OneWare.Essentials.Models;
using OneWare.Essentials.PackageManager;
using OneWare.Essentials.PackageManager.Compatibility;
using OneWare.Essentials.Services;
using OneWare.PackageManager.Models;

namespace OneWare.PackageManager.ViewModels;

public class PackageViewModel : PackageListEntryViewModel, IDisposable
{
    private readonly IHttpService _httpService;
    private readonly IPackageService _packageService;
    private readonly IWindowService _windowService;
    private readonly IApplicationStateService _applicationStateService;
    private readonly ILogger _logger;
    
    private IPackageState _packageState;

    private IDisposable? _primaryButtonBrushSubscription;

    private IDisposable? _statusSubscription;

    private bool _resolveImageStarted;

    private bool _resolveTabsStarted;

    /// <summary>
    ///     Identifies the current tab resolve run. A package state swap invalidates an in flight run so a
    ///     stale one cannot append its results to the tabs of the new package.
    /// </summary>
    private int _resolveTabsGeneration;

    public PackageViewModel(IPackageState packageState, IPackageService packageService, IHttpService httpService,
        IWindowService windowService, IApplicationStateService applicationStateService, ILogger logger)
    {
        _packageState = packageState;
        _packageService = packageService;
        _httpService = httpService;
        _windowService = windowService;
        _applicationStateService = applicationStateService;
        _logger = logger;

        ResolveIconCommand = new AsyncRelayCommand(ResolveIconAsync);

        RemoveCommand = new AsyncRelayCommand<Control?>(ConfirmAndRemoveAsync,
            _ => PackageState.Status is PackageStatus.Installed or PackageStatus.UpdateAvailable
                or PackageStatus.UpdateAvailablePrerelease);

        InstallCommand = new AsyncRelayCommand<Control?>(
            x => ConfirmLicenseAndDownloadAsync(x, PackageState, SelectedVersionModel!.Version),
            _ => PackageState.Status is PackageStatus.Available);

        UpdateCommand = new AsyncRelayCommand<Control?>(async x =>
                await ReportFailureAsync(
                    await _packageService.UpdateAsync(PackageState.Package.Id!, SelectedVersionModel!.Version),
                    PackageState, x),
            _ => PackageState.Status is PackageStatus.UpdateAvailable or PackageStatus.UpdateAvailablePrerelease
                or PackageStatus.Installed);

        CancelCommand = new RelayCommand(() => _packageService.CancelInstall(PackageState.Package.Id!),
            () => PackageState.Status is PackageStatus.Installing);

        SubscribeToStatus();
        InitPackage();
    }

    public bool IsTabsResolved
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>
    ///     Whether an update is available. Shown as a badge on the row, it never affects the position of
    ///     the package in the list.
    /// </summary>
    public bool HasUpdate => PackageState.Status is PackageStatus.UpdateAvailable
        or PackageStatus.UpdateAvailablePrerelease;

    /// <summary>
    ///     Raised whenever the package status changed, used to keep the live update count in sync.
    /// </summary>
    public event EventHandler? StatusChanged;

    public IPackageState PackageState
    {
        get => _packageState;
        set
        {
            if (ReferenceEquals(_packageState, value)) return;

            SetProperty(ref _packageState, value);
            // The status observable is bound to a single state instance, it has to follow the swap.
            SubscribeToStatus();
            InitPackage();
        }
    }

    public IImage? Image
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public ObservableCollection<PackageVersionModel> PackageVersionModels { get; } = new();
    public ObservableCollection<TabModel> Tabs { get; } = [];
    public ObservableCollection<LinkModel> Links { get; } = [];

    public PackageVersionModel? SelectedVersionModel
    {
        get;
        set
        {
            SetProperty(ref field, value);
            UpdateStatus();
            _ = CheckSelectedVersionCompatibilityAsync();
        }
    }

    public string PrimaryButtonText
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    public IBrush? PrimaryButtonBrush
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public ICommand? MainButtonCommand
    {
        get;
        set => SetProperty(ref field, value);
    }

    public AsyncRelayCommand<Control?> RemoveCommand { get; }

    public AsyncRelayCommand<Control?> InstallCommand { get; }

    public AsyncRelayCommand<Control?> UpdateCommand { get; }

    public ICommand CancelCommand { get; }

    /// <summary>
    /// Resolves the package icon lazily, invoked when the package entry enters the visual tree.
    /// </summary>
    public ICommand ResolveIconCommand { get; }

    public void Dispose()
    {
        _statusSubscription?.Dispose();
        _statusSubscription = null;
        _primaryButtonBrushSubscription?.Dispose();
        _primaryButtonBrushSubscription = null;
    }

    private void SubscribeToStatus()
    {
        _statusSubscription?.Dispose();
        _statusSubscription = PackageState.WhenValueChanged(x => x.Status).Subscribe(_ => UpdateStatus());
    }

    private void InitPackage()
    {
        Links.Clear();
        if (PackageState.Package.Links != null)
            Links.AddRange(PackageState.Package.Links.Select(x => new LinkModel(x.Name ?? "Link", x.Url ?? "")));

        PackageVersionModels.Clear();
        if (PackageState.Package.Versions != null)
            PackageVersionModels.AddRange(PackageState.Package.Versions
                .OrderByDescending(x =>
                {
                    if (SemanticVersion.TryParse(x.Version, out var v)) return v;
                    return SemanticVersion.Empty;
                })
                .Select(x => new PackageVersionModel(x)));

        var target = PackageState.ResolveTargetVersion();

        SelectedVersionModel = PackageVersionModels.FirstOrDefault(x => x.Version == target);

        var tabsWereResolved = _resolveTabsStarted;
        _resolveTabsStarted = false;
        _resolveTabsGeneration++;
        Tabs.Clear();
        IsTabsResolved = false;

        var iconWasRequested = _resolveImageStarted;
        _resolveImageStarted = false;

        UpdateStatus();

        // Only reload icon and tabs if they were requested before, both are resolved lazily.
        if (iconWasRequested) _ = ResolveIconAsync();
        if (tabsWereResolved) _ = ResolveTabsAsync();
    }

    private void UpdateStatus()
    {
        SemanticVersion.TryParse(SelectedVersionModel?.Version.Version, out var sV);
        SemanticVersion.TryParse(PackageState.InstalledVersion?.Version, out var iV);

        MainButtonCommand = null;
        var primaryButtonBrushObservable = Application.Current!.GetResourceObservable("ThemeBorderMidBrush");
        switch (PackageState.Status)
        {
            case PackageStatus.Available:
                PrimaryButtonText = "Install";
                primaryButtonBrushObservable = Application.Current!.GetResourceObservable("ThemeAccentBrush");
                MainButtonCommand = InstallCommand;
                break;
            case PackageStatus.UpdateAvailable when sV > iV:
            case PackageStatus.UpdateAvailablePrerelease when sV > iV:
            // No update is offered, but the user explicitly picked a newer version (e.g. a prerelease)
            case PackageStatus.Installed when iV != null && sV > iV:
                PrimaryButtonText = "Update";
                primaryButtonBrushObservable = Application.Current!.GetResourceObservable("ThemeAccentBrush");
                MainButtonCommand = UpdateCommand;
                break;
            case PackageStatus.Installed:
            case PackageStatus.UpdateAvailable:
            case PackageStatus.UpdateAvailablePrerelease:
                PrimaryButtonText = "Remove";
                MainButtonCommand = RemoveCommand;
                break;
            case PackageStatus.Installing:
                PrimaryButtonText = "Cancel";
                MainButtonCommand = CancelCommand;
                primaryButtonBrushObservable = Application.Current!.GetResourceObservable("ThemeControlMidBrush");
                break;
            case PackageStatus.Unavailable when PackageState.InstalledVersion != null:
                PrimaryButtonText = "Remove";
                MainButtonCommand = RemoveCommand;
                break;
            case PackageStatus.Unavailable:
                PrimaryButtonText = "Unavailable";
                break;
            case PackageStatus.NeedRestart:
                PrimaryButtonText = "Restart Required";
                MainButtonCommand = new AsyncRelayCommand<Control?>(AskForRestartAsync);
                primaryButtonBrushObservable = Application.Current!.GetResourceObservable("ThemeControlMidBrush");
                break;
        }

        _primaryButtonBrushSubscription?.Dispose();
        _primaryButtonBrushSubscription = primaryButtonBrushObservable!.Subscribe(x =>
        {
            PrimaryButtonBrush = x as IBrush;
        });

        OnPropertyChanged(nameof(HasUpdate));
        StatusChanged?.Invoke(this, EventArgs.Empty);

        RemoveCommand.NotifyCanExecuteChanged();
        InstallCommand.NotifyCanExecuteChanged();
        UpdateCommand.NotifyCanExecuteChanged();
        (CancelCommand as RelayCommand)?.NotifyCanExecuteChanged();
    }

    private async Task ConfirmAndRemoveAsync(Control? control)
    {
        // Remove lives in a flyout, whose popup is not a Window, so fall back to the active window
        var owner = TopLevel.GetTopLevel(control) as Window
                    ?? (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?
                    .Windows.FirstOrDefault(x => x.IsActive);

        var dependents = _packageService.GetInstalledDependents(PackageState.Package.Id!);

        var message = $"Do you really want to remove {GetDisplayName(PackageState.Package)}?";
        if (dependents.Count > 0)
            message += "\n\nThe following packages require it and will be removed as well:\n" +
                       string.Join("\n", dependents.Select(x => $"• {GetDisplayName(x.Package)}"));

        var result = await _windowService.ShowYesNoAsync("Remove Package", message, MessageBoxIcon.Warning, owner);

        if (result != MessageBoxStatus.Yes) return;

        foreach (var dependent in dependents)
            if (!await _packageService.RemoveAsync(dependent.Package.Id!))
                return;

        await _packageService.RemoveAsync(PackageState.Package.Id!);
    }

    private async Task ConfirmLicenseAndDownloadAsync(Control? control, IPackageState model, PackageVersion version)
    {
        var topLevel = TopLevel.GetTopLevel(control);

        if (version.IsPrerelease)
        {
            var warningResult = await ContainerLocator.Container!.Resolve<IWindowService>()
                .ShowYesNoAsync("Install Prerelease",
                    "The selected version is a prerelease version. Bugs are expected. Do you want to continue?",
                    MessageBoxIcon.Warning, topLevel as Window);

            if (warningResult != MessageBoxStatus.Yes) return;
        }

        var dependencies = _packageService.ResolveDependencies(model.Package.Id!, version);

        if (!dependencies.CanInstall)
        {
            await _windowService.ShowMessageAsync("Installation Failed",
                $"{GetDisplayName(model.Package)} requires packages that are not available:\n" +
                string.Join("\n", dependencies.Unresolved.Select(x => $"• {x.Id} {x.MinVersion}")),
                MessageBoxIcon.Warning, topLevel as Window);
            return;
        }

        if (dependencies.ToInstall.Count > 0)
        {
            var dependencyResult = await _windowService.ShowYesNoAsync("Install Dependencies",
                $"{GetDisplayName(model.Package)} requires the following packages. They will be installed as well:\n" +
                string.Join("\n", dependencies.ToInstall.Select(x => $"• {GetDisplayName(x.State.Package)} {x.Version.Version}")),
                MessageBoxIcon.Info, topLevel as Window);

            if (dependencyResult != MessageBoxStatus.Yes) return;

            foreach (var dependency in dependencies.ToInstall)
            {
                if (!dependency.State.Package.AcceptLicenseBeforeDownload) continue;

                var license = await _packageService.DownloadLicenseAsync(dependency.State.Package);
                if (license == null)
                {
                    await _windowService.ShowMessageAsync("Installation Failed",
                        $"The license of {GetDisplayName(dependency.State.Package)} could not be loaded.",
                        MessageBoxIcon.Warning, topLevel as Window);
                    return;
                }

                if (!await ConfirmLicenseAsync($"Confirm License - {GetDisplayName(dependency.State.Package)}",
                        license, topLevel as Window))
                    return;
            }
        }

        if (model.Package.AcceptLicenseBeforeDownload)
        {
            if (Tabs.FirstOrDefault(x => x.Title == "License") is not { } licenseTab) return;

            if (!await ConfirmLicenseAsync("Confirm License", licenseTab.Content, topLevel as Window)) return;
        }

        await ReportFailureAsync(await _packageService.InstallAsync(model.Package.Id!, version), model, control);
    }

    private async Task ReportFailureAsync(PackageInstallResult installResult, IPackageState model, Control? control)
    {
        var topLevel = TopLevel.GetTopLevel(control);

        if (installResult.Status is PackageInstallResultReason.Incompatible)
        {
            if (installResult.CompatibilityRecord != null)
            {
                await _windowService.ShowMessageAsync("Installation Failed",
                    $"Package is incompatible with current version of OneWare\n{installResult.CompatibilityRecord.Report}", MessageBoxIcon.Warning, topLevel as Window);
            }
        }
        else if (installResult.Status is PackageInstallResultReason.MissingDependency)
        {
            await _windowService.ShowMessageAsync("Installation Failed",
                $"A package required by {GetDisplayName(model.Package)} could not be installed." +
                (installResult.CompatibilityRecord is { IsCompatible: false } record ? $"\n{record.Report}" : ""),
                MessageBoxIcon.Warning, topLevel as Window);
        }
    }

    private static string GetDisplayName(Package package)
    {
        return package.Name ?? package.Id ?? "Package";
    }

    private static async Task<bool> ConfirmLicenseAsync(string title, string license, Window? owner)
    {
        var confirmLicenseResult = await ContainerLocator.Container!.Resolve<IWindowService>()
            .ShowMessageBoxAsync(new MessageBoxRequest
            {
                Title = title,
                Icon = MessageBoxIcon.Info,
                Message = license,
                Buttons =
                [
                    new MessageBoxButton
                    {
                        Text = "Accept",
                        Role = MessageBoxButtonRole.Yes,
                        Style = MessageBoxButtonStyle.Primary,
                        IsDefault = true
                    },
                    new MessageBoxButton
                    {
                        Text = "Decline",
                        Role = MessageBoxButtonRole.No,
                        Style = MessageBoxButtonStyle.Secondary,
                    }
                ]
            }, owner);

        return confirmLicenseResult.IsAccepted;
    }

    /// <summary>
    /// Resolves the package icon. Called when the package becomes visible in the package list.
    /// </summary>
    public async Task ResolveIconAsync()
    {
        if (_resolveImageStarted) return;
        _resolveImageStarted = true;

        IImage? icon = null;

        try
        {
            icon = await _packageService.DownloadPackageIconAsync(PackageState.Package);
        }
        catch (Exception e)
        {
            // Failing icons are not critical and must never be reported to the user
            _logger.LogDebug(e, "Failed to resolve icon for package {PackageId}", PackageState.Package.Id);
        }

        if (icon == null)
        {
            var iconObservable = Application.Current!.GetResourceObservable("BoxIcons.RegularExtension");
            iconObservable.Subscribe(x => { Image = x as IImage; });
        }
        else
        {
            Image = icon;
        }
    }

    public async Task ResolveTabsAsync()
    {
        if (_resolveTabsStarted) return;
        _resolveTabsStarted = true;

        var generation = _resolveTabsGeneration;

        IsTabsResolved = false;
        Tabs.Clear();

        // Collected separately, the awaits below give a newer run the chance to take over.
        var resolved = new List<TabModel>();

        if (PackageState.Package.Tabs != null)
            foreach (var tab in PackageState.Package.Tabs)
            {
                if (tab.ContentUrl == null) continue;
                var content = await _httpService.DownloadTextAsync(tab.ContentUrl);

                if (generation != _resolveTabsGeneration) return;

                resolved.Add(new TabModel(tab.Title ?? "Title", content ?? "Failed Loading Content"));
            }

        if (generation != _resolveTabsGeneration) return;

        Tabs.Clear();
        Tabs.AddRange(resolved);
        IsTabsResolved = true;
    }

    private async Task CheckSelectedVersionCompatibilityAsync()
    {
        if (SelectedVersionModel == null) return;
        if (PackageState.Package.Id == null) return;

        if (SelectedVersionModel.CompatibilityReport == null)
            SelectedVersionModel.CompatibilityReport =
                await _packageService.CheckCompatibilityAsync(PackageState.Package.Id!, SelectedVersionModel.Version);
    }

    private async Task AskForRestartAsync(Control? owner)
    {
        var ownerWindow = TopLevel.GetTopLevel(owner) as Window;

        var result = await _windowService.ShowYesNoAsync(
            "Restart now?",
            "The changes to this package require a restart to be effective. Do you want to restart now?",
            MessageBoxIcon.Warning, ownerWindow);

        if (result == MessageBoxStatus.Yes)
        {
            ContainerLocator.Container.Resolve<PackageManagerViewModel>().AskForRestart = false;
            _ = _applicationStateService.TryRestartAsync();
        }
    }
}
