using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Core;
using Dock.Model.Mvvm.Controls;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OneWare.Acp;
using OneWare.Chat;
using OneWare.CloudIntegration;
using OneWare.Copilot;
using OneWare.Core.Services;
using OneWare.Core.Data;
using OneWare.Core.ModuleLogic;
using OneWare.Core.ViewModels.DockViews;
using OneWare.Core.ViewModels.Windows;
using OneWare.Core.Views.Windows;
using OneWare.Cpp;
using OneWare.Essentials.Enums;
using OneWare.Essentials.Helpers;
using OneWare.Essentials.Models;
using OneWare.Essentials.PackageManager;
using OneWare.Essentials.Services;
using OneWare.OssCadSuiteIntegration;
using OneWare.PackageManager;
using OneWare.PackageManager.ViewModels;
using OneWare.PackageManager.Views;
using OneWare.Python;
using OneWare.SerialMonitor;
using OneWare.SoftwareProjectSystem;
using OneWare.SourceControl;
using OneWare.Studio.Desktop.ViewModels;
using OneWare.Studio.Desktop.Views;
using OneWare.TerminalManager;
using OneWare.ToolEngine;
using OneWare.TypeScript;
using OneWare.Updater;
using OneWare.Updater.ViewModels;
using OneWare.Updater.Views;
using OneWare.Verilog;
using OneWare.Vhdl;

namespace OneWare.Studio.Desktop;

public class DesktopStudioApp : StudioApp
{
    protected override void ConfigureModuleCatalog(OneWareModuleCatalog moduleCatalog)
    {
        base.ConfigureModuleCatalog(moduleCatalog);

        moduleCatalog.AddModule<UpdaterModule>();
        moduleCatalog.AddModule<PackageManagerModule>();
        moduleCatalog.AddModule<TerminalManagerModule>();
        moduleCatalog.AddModule<SourceControlModule>();
        moduleCatalog.AddModule<SerialMonitorModule>();
        moduleCatalog.AddModule<CppModule>();
        moduleCatalog.AddModule<SoftwareProjectSystemModule>();
        //moduleCatalog.AddModule<CSharpModule>();
        moduleCatalog.AddModule<VhdlModule>();
        moduleCatalog.AddModule<VerilogModule>();
        moduleCatalog.AddModule<ToolEngineModule>();
        moduleCatalog.AddModule<OssCadSuiteIntegrationModule>();
        moduleCatalog.AddModule<PythonModule>();
        moduleCatalog.AddModule<TypeScriptModule>();
        moduleCatalog.AddModule<ChatModule>();
        moduleCatalog.AddModule<CopilotModule>();
        moduleCatalog.AddModule<AcpModule>();
        moduleCatalog.AddModule<OneWareCloudIntegrationModule>();
    }

    protected override void LoadStartupPlugins()
    {
        try
        {
            var modulePaths = new List<string>();
            foreach (var path in PluginAssemblyLoader.ParseModulePaths(
                         Environment.GetEnvironmentVariable("ONEWARE_MODULES")))
                if (Directory.Exists(path)) modulePaths.Add(path);
                else Services.Resolve<ILogger>().Error($"Plugin folder of --modules not found: {path}");

            var plugins = PluginAssemblyLoader.SelectPlugins(modulePaths,
                Directory.GetDirectories(Paths.PluginsDirectory));

            // Loaded together, so plugins that extend another plugin are loaded after it
            Services.Resolve<IPluginService>().AddPlugins(plugins);
        }
        catch (Exception e)
        {
            Services.Resolve<ILogger>().Error(e.Message, e);
        }
    }

    protected override Window? CreateSplashWindow()
    {
        return new SplashWindow();
    }

    protected override void OnInitializationCompleted()
    {
        base.OnInitializationCompleted();

        Services.Resolve<IApplicationStateService>().RegisterPathLaunchAction(x => _ = PathOpenTaskAsync(x));
        Services.Resolve<IApplicationStateService>().RegisterShutdownAction(Program.ReleaseLock);

        var ipcCommands = Services.Resolve<IIpcCommandService>();
        ipcCommands.RegisterCommand(StudioInstanceChannel.ActivateCommand, _ =>
        {
            Program.ActivateMainWindow();
            return Task.CompletedTask;
        });
        ipcCommands.RegisterCommand(StudioInstanceChannel.ShutdownCommand, _ =>
        {
            Services.Resolve<ILogger>().Log("Shutting down via IPC request");
            Program.ActivateMainWindow();
            return Services.Resolve<IApplicationStateService>().TryShutdownAsync();
        });
    }

    private async Task PathOpenTaskAsync(string? path)
    {
        var filePath = path;
        //Check file exists
        if (File.Exists(filePath))
        {
            var dockService = Services.Resolve<IMainDockService>();

            var views = dockService.SearchView<Document>();

            foreach (var view in views.ToArray())
                if (view is IDockable dockable)
                    dockService.CloseDockable(dockable);

            var extension = Path.GetExtension(filePath);

            var manager = Services.Resolve<IProjectManagerService>().GetManagerByExtension(extension);

            if (manager != null)
            {
                await Services.Resolve<IProjectExplorerService>().LoadProjectAsync(filePath, manager);
            }
            else if (extension.StartsWith(".", StringComparison.OrdinalIgnoreCase))
            {
                _ = Services.Resolve<IMainDockService>().OpenFileAsync(filePath);
            }
            else
            {
                Services.Resolve<ILogger>()?.Warning("Could not load file/directory " + filePath);
            }
        }
    }

    protected override void RegisterServices(IServiceCollection services)
    {
        base.RegisterServices(services);

        services.AddSingleton<AiReleaseWindowViewModel>();
        services.AddSingleton<OneAiPromotionViewModel>();
    }

    protected override AvaloniaObject CreateShell()
    {
        var shell = base.CreateShell();

        Services.Resolve<ISettingsService>().Register(AiReleaseWindowViewModel.ShowReleaseNotificationKey, true);
        Services.Resolve<ISettingsService>().Register(OneAiPromotionViewModel.ShowPromotionKey, true);

        Services.Resolve<IWindowService>().RegisterUiExtension(UiExtensionPoints.WelcomeHeader,
            new OneWareUiExtension(_ => new OneAiPromotionView
            {
                DataContext = Services.Resolve<OneAiPromotionViewModel>()
            }));

        return shell;
    }

    protected override async Task LoadContentAsync()
    {
        try
        {
            var cloudHost = Services.Resolve<ISettingsService>()
                .GetSettingValue<string>(OneWareCloudIntegrationModule.OneWareCloudHostKey);

            var repositories =
                Environment.GetEnvironmentVariable("ONEWARE_PACKAGE_REPOSITORY") is { } repositoryOverride &&
                !string.IsNullOrWhiteSpace(repositoryOverride)
                    ? repositoryOverride
                        .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    : [
                        new Uri(new Uri(cloudHost), "api/studio/packages").AbsoluteUri,
                        "https://raw.githubusercontent.com/one-ware/OneWare.PublicPackages/main/oneware-packages.json"
                    ];

            Services.Resolve<IPackageService>().RegisterPackageRepositoryWithFallback(repositories);
        
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime)
            {
                var key = Services.Resolve<IApplicationStateService>()
                    .AddState("Loading last projects...", AppState.Loading);
                await Services.Resolve<IProjectExplorerService>().OpenLastProjectsFileAsync();
                Services.Resolve<IMainDockService>().InitializeContent();
                Services.Resolve<IApplicationStateService>().RemoveState(key, "Projects loaded!");
                Services.Resolve<ILogger>()?.Log("Loading last projects finished");

                if (Environment.GetEnvironmentVariable("ONEWARE_OPEN_PATH") is { } pathOpen)
                    Services.Resolve<IApplicationStateService>().ExecutePathLaunchActions(pathOpen);
            }

            // trigger AutoLaunch Actions
            await base.LoadContentAsync();
        }
        finally
        {
            // Messages from other instances or CLI commands are queued until startup content is loaded.
            Program.SignalIpcReady();
        }

        var settingsService = Services.Resolve<ISettingsService>();
        var packageService = Services.Resolve<IPackageService>();

        var versionGotUpdated = false;
        List<IPackageState>? updatePackages = null;
        var showOneWareAiNotification = false;

        try
        {
            //step 1: IDE got updated
            //check if the current version is newer than the previous
            if (Version.TryParse(settingsService.GetSettingValue<string>("LastVersion"), out var lastVersion) &&
                lastVersion < Assembly.GetExecutingAssembly().GetName().Version)
            {
                //update the version in settings
                settingsService.SetSettingValue("LastVersion", Global.VersionCode);
                versionGotUpdated = true;
            }

            //step 2: Load the installed plugins
            await packageService.RefreshAsync(false);

            //step 3: Get dated plugins
            updatePackages = packageService.Packages
                .Where(x => x.Value.Status is PackageStatus.UpdateAvailable or PackageStatus.UpdateAvailablePrerelease
                            && x.Value.ResolveUpdateVersion() != null)
                .Select(x => x.Value)
                .ToList();

            //step 5: Check if the OneWare.AI notification should be shown
            //the setting refer to the dialog option "Don't show this again"
            showOneWareAiNotification =
                SettingsService.GetSettingValue<bool>(AiReleaseWindowViewModel.ShowReleaseNotificationKey);
        }
        catch (Exception e)
        {
            Services.Resolve<ILogger>().Error(e.Message, e);
        }

        try
        {
            //IDE got updated
            if (versionGotUpdated)
            {
                Services.Resolve<IApplicationStateService>().AddNotification(new ApplicationNotification()
                {
                    Message = "OneWare got updated to " + Global.VersionCode + "!",
                    Command = new RelayCommand(() => Services.Resolve<IWindowService>().Show(new ChangelogView
                    {
                        DataContext = Services.Resolve<ChangelogViewModel>()
                    }))
                });
            }

            //Add a single notification for all updatable packages
            if (updatePackages?.Count > 0)
            {
                foreach (var updatePackage in updatePackages)
                {
                    Services.Resolve<IApplicationStateService>().AddNotification(new ApplicationNotification()
                    {
                        Message =
                            $"Update available: {updatePackage.Package.Name} {updatePackage.ResolveUpdateVersion()?.Version}",
                        Command = new AsyncRelayCommand(() => Services.Resolve<IPackageWindowService>()
                            .ShowExtensionManagerAsync(updatePackage.Package!.Id!))
                    });
                }

                var packageCount = updatePackages.Count;
                var packageLabel = packageCount == 1 ? "package update" : "package updates";

                Services.Resolve<IWindowService>().ShowNotificationWithButton("Package updates available",
                    $"{packageCount} {packageLabel} available.",
                    "Update all", () => _ = Services.Resolve<IPackageWindowService>().ShowAndUpdateAllAsync());
            }

            //Ask to install the OneWare.AI extension
            if (showOneWareAiNotification && Environment.GetEnvironmentVariable("ONEWARE_OPEN_URL") == null &&
                Environment.GetEnvironmentVariable("ONEWARE_AUTOLAUNCH") == null)
            {
                var aiReleaseWindowVm = Services.Resolve<AiReleaseWindowViewModel>();
                //check if the specified extension is already installed
                if (aiReleaseWindowVm.ExtensionIsAlreadyInstalled(Services.Resolve<IPluginService>()))
                    return;

                //if not, notify the user that the OneWare.AI extension is available
                Dispatcher.UIThread.Post(() =>
                {
                    Services.Resolve<IWindowService>().Show(new AiReleaseWindow
                    {
                        DataContext = aiReleaseWindowVm
                    });
                });
            }
        }
        catch (Exception e)
        {
            Services.Resolve<ILogger>().Error(e.Message, e);
        }
    }
}