using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using DynamicData.Binding;
using OneWare.Essentials.Helpers;
using OneWare.Essentials.ProjectActions;
using Microsoft.Extensions.DependencyInjection;
using OneWare.Essentials.Enums;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;
using OneWare.Essentials.ViewModels;
using OneWare.ProjectExplorer.Services;
using OneWare.ProjectExplorer.ViewModels;
using OneWare.ProjectExplorer.Views;

namespace OneWare.ProjectExplorer;

public class ProjectExplorerModule : OneWareModuleBase
{
    public override void RegisterServices(IServiceCollection services)
    {
        services.AddSingleton<IFileWatchService, FileWatchService>();
        services.AddSingleton<ProjectExplorerViewModel>();
        services.AddSingleton<IProjectExplorerService>(provider => provider.Resolve<ProjectExplorerViewModel>());
        services.AddSingleton<IProjectActionService, ProjectActionService>();
        services.AddSingleton<ProjectActionToolBarViewModel>();
    }

    public override void Initialize(IServiceProvider serviceProvider)
    {
        serviceProvider.Resolve<ISettingsService>().RegisterSetting("General", "Project Explorer",
            ProjectExplorerViewModel.ShowHiddenFilesKey, new CheckBoxSetting("Show hidden files", true)
            {
                HoverDescription =
                    "Shows files and folders that start with a dot or are marked as hidden. " +
                    "Version control folders such as .git are never shown."
            });

        if (serviceProvider.Resolve<IProjectExplorerService>() is not ProjectExplorerViewModel vm) return;

        var dockService = serviceProvider.Resolve<IMainDockService>();
        var windowService = serviceProvider.Resolve<IWindowService>();

        dockService.RegisterLayoutExtension<IProjectExplorerService>(DockShowLocation.Left);

        windowService.RegisterUiExtension(UiExtensionPoints.ProjectSelector, new OneWareUiExtension(_ =>
            new ProjectExplorerMainWindowToolBarExtension
            {
                DataContext = vm
            }));

        var actionToolBarViewModel = serviceProvider.Resolve<ProjectActionToolBarViewModel>();

        windowService.RegisterUiExtension(UiExtensionPoints.MainToolBar, new OneWareUiExtension(_ =>
            new ProjectActionToolBarView
            {
                DataContext = actionToolBarViewModel
            }));

        RegisterProjectActionMenu(windowService, serviceProvider.Resolve<IProjectActionService>(), vm);

        windowService.RegisterMenuItem(MenuPaths.Main, new MenuItemModel("File")
        {
            Priority = -10,
            Header = "File"
        });

        windowService.RegisterMenuItem(MenuPaths.FileOpen,
            new MenuItemModel("File")
            {
                Header = "File",
                Command = new RelayCommand(() => _ = vm.OpenFileDialogAsync()),
                Priority = 10,
                Icon = new IconModel("VsImageLib.NewFileCollection16X")
            });

        windowService.RegisterMenuItem(MenuPaths.FileNew,
            new MenuItemModel("File")
            {
                Header = "File",
                Command = new RelayCommand(() => _ = vm.ImportFileDialogAsync()),
                Priority = 10,
                Icon = new IconModel("VsImageLib.NewFileCollection16X")
            });

        windowService.RegisterMenuItem(MenuPaths.ToolWindows,
            new MenuItemModel("Project Explorer")
            {
                Header = "Project Explorer",
                Command = new RelayCommand(() => dockService.Show(serviceProvider.Resolve<IProjectExplorerService>(), DockShowLocation.Left)),
                Icon = new IconModel(ProjectExplorerViewModel.IconKey)
            });
    }

    // The Build menu works for every project type, including those with their own toolbar (e.g. FPGA).
    private static void RegisterProjectActionMenu(IWindowService windowService, IProjectActionService actionService,
        IProjectExplorerService projectExplorerService)
    {
        windowService.RegisterMenuItem(MenuPaths.Main, new MenuItemModel("Build")
        {
            Header = "Build",
            Priority = 150
        });

        var items = new (ProjectActionKind Kind, string Header, string Icon, KeyGesture? Gesture)[]
        {
            (ProjectActionKind.Build, "Build", "CreateIcon",
                new KeyGesture(Key.B, KeyModifiers.Shift | PlatformHelper.ControlKey)),
            (ProjectActionKind.Clean, "Clean", "Material.DeleteSweep", null),
            (ProjectActionKind.Run, "Run", "MaterialDesign.PlayArrow", new KeyGesture(Key.F5, PlatformHelper.ControlKey)),
            (ProjectActionKind.Program, "Program", "VsImageLib.Download16X", null),
            (ProjectActionKind.Debug, "Debug", "Codeicons.Debug", new KeyGesture(Key.F5))
        };

        var models = items.Select(item => (item.Kind, Model: new MenuItemModel(item.Header)
        {
            Header = item.Header,
            Command = new AsyncRelayCommand(() => actionService.ExecuteAsync(item.Kind)),
            Icon = new IconModel(item.Icon),
            InputGesture = item.Gesture
        })).ToArray();

        void UpdateEnabled()
        {
            foreach (var (kind, model) in models)
                model.IsEnabled = !actionService.IsBusy && actionService.CanExecute(kind);
        }

        actionService.StateChanged += (_, _) => Dispatcher.UIThread.Post(UpdateEnabled);
        projectExplorerService.WhenValueChanged(x => x.ActiveProject).Subscribe(_ => UpdateEnabled());

        windowService.RegisterMenuItem(MenuPaths.Build, models.Select(x => x.Model).ToArray());
    }
}