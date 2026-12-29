using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using OneWare.Essentials.Enums;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;
using OneWare.Essentials.ViewModels;
using OneWare.SourceControl.LoginProviders;
using OneWare.SourceControl.Settings;
using OneWare.SourceControl.ViewModels;
using OneWare.SourceControl.Views;

namespace OneWare.SourceControl;

public class SourceControlModule : OneWareModuleBase
{
    public const string GitHubAccountNameKey = "SourceControl_GitHub_AccountName";

    public override void RegisterServices(IServiceCollection services)
    {
        services.AddTransient<CompareGitViewModel>();
        services.AddSingleton<SourceControlViewModel>();
        services.AddSingleton<GitHubAccountSettingViewModel>();
        services.AddSingleton<GithubLoginProvider>();
    }

    public override void Initialize(IServiceProvider serviceProvider)
    {
        var settingsService = serviceProvider.Resolve<ISettingsService>();
        var windowService = serviceProvider.Resolve<IWindowService>();

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            Environment.SetEnvironmentVariable("GCM_CREDENTIAL_STORE", "secretservice");

        settingsService.RegisterCustom("Team Explorer", "GitHub", GitHubAccountNameKey, new GitHubAccountSetting());

        settingsService.RegisterSettingCategory("Team Explorer", 10, "VsImageLib.Team16X");
        settingsService.RegisterSetting("Team Explorer", "Fetch", "SourceControl_AutoFetchEnable",
            new CheckBoxSetting("Auto fetch", true)
            {
                HoverDescription = "Fetch remote changes automatically without prompting for login"
            });
        settingsService.RegisterSetting("Team Explorer", "Fetch", "SourceControl_AutoFetchDelay",
            new SliderSetting("Auto fetch interval", 60, 5, 60, 5)
            {
                HoverDescription = "Interval in seconds"
            });
        settingsService.RegisterSetting("Team Explorer", "Changes", "SourceControl_WatchChanges",
            new CheckBoxSetting("Detect changes automatically", true)
            {
                HoverDescription = "Refresh when files or the repository change on disk and when the window gets focus"
            });
        settingsService.RegisterSetting("Team Explorer", "Changes", "SourceControl_PollChangesEnable",
            new CheckBoxSetting("Poll for changes", true)
            {
                HoverDescription = "Refresh periodically when file system changes can not be detected (e.g. on network drives)"
            });
        settingsService.RegisterSetting("Team Explorer", "Changes", "SourceControl_PollChangesDelay",
            new SliderSetting("Poll changes interval", 5, 1, 60, 1)
            {
                HoverDescription = "Interval in seconds"
            });
        settingsService.RegisterSetting("Team Explorer", "Graph", "SourceControl_GraphShowAllBranches",
            new CheckBoxSetting("Show all branches", false)
            {
                HoverDescription = "Show every local and remote branch in the graph instead of only the current branch and its upstream"
            });

        var dockService = serviceProvider.Resolve<IMainDockService>();
        dockService.RegisterLayoutExtension<SourceControlViewModel>(DockShowLocation.Left);

        windowService.RegisterMenuItem(MenuPaths.ToolWindows, new MenuItemModel("SourceControl")
        {
            Header = "Source Control",
            Command = new RelayCommand(() => dockService.Show(serviceProvider.Resolve<SourceControlViewModel>(), DockShowLocation.Left)),
            Icon = new IconModel(SourceControlViewModel.IconKey)
        });

        if (serviceProvider.Resolve<SourceControlViewModel>() is not { } vm) return;

        windowService.RegisterUiExtension(UiExtensionPoints.CompactToolBar, new OneWareUiExtension(_ =>
            new SourceControlBranchView
            {
                DataContext = vm
            }));

        windowService.RegisterUiExtension(UiExtensionPoints.StatusBarRight, new OneWareUiExtension(_ =>
            new SourceControlMainWindowBottomRightExtension
            {
                DataContext = vm
            }));
    }
}
