using System.Collections.ObjectModel;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DynamicData;
using DynamicData.Binding;
using OneWare.ApplicationCommands.ViewModels;
using OneWare.ApplicationCommands.Views;
using OneWare.Core.Services;
using OneWare.Core.ViewModels.DockViews;
using OneWare.Core.Views.Windows;
using OneWare.Essentials.Commands;
using OneWare.Essentials.Controls;
using OneWare.Essentials.Extensions;
using OneWare.Essentials.Helpers;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;
using OneWare.Essentials.ViewModels;
using OneWare.Settings.ViewModels;
using OneWare.Settings.Views;

namespace OneWare.Core.ViewModels.Windows;

public class MainWindowViewModel : ObservableObject
{
    private readonly IApplicationCommandService _applicationCommandService;
    private readonly ISettingsService _settingsService;
    private readonly IWindowService _windowService;

    private IEditor? _currentEditor;

    private CompositeDisposable _currentEditorSubscriptionDisposable = new();
    private FlexibleWindow? _lastManagerWindow;

    private IReadOnlyList<BreadcrumbItem> _breadcrumbs = [];
    private bool _isCompactLayout;

    private string _title;

    public MainWindowViewModel(IPaths paths, IApplicationStateService applicationStateService,
        IWindowService windowService, IMainDockService mainDockService,
        ISettingsService settingsService, IApplicationCommandService applicationCommandService)
    {
        _applicationCommandService = applicationCommandService;
        ApplicationStateService = applicationStateService;
        _windowService = windowService;
        MainDockService = mainDockService;
        Paths = paths;
        _settingsService = settingsService;

        RoundToolBarExtension = windowService.GetUiExtensions(UiExtensionPoints.MainToolBar);
        LeftToolBarExtension = windowService.GetUiExtensions(UiExtensionPoints.MainToolBarLeft);
        RightToolBarExtension = windowService.GetUiExtensions(UiExtensionPoints.MainToolBarRight);
        BottomRightExtension = windowService.GetUiExtensions(UiExtensionPoints.StatusBarRight);
        ProjectSelectorExtension = windowService.GetUiExtensions(UiExtensionPoints.ProjectSelector);
        CompactToolBarExtension = windowService.GetUiExtensions(UiExtensionPoints.CompactToolBar);
        
        MainMenu = windowService.GetMenuItems(MenuPaths.Main);

        _title = paths.AppName;

        MainDockService.WhenValueChanged(x => x.CurrentDocument).Subscribe(x =>
        {
            if (x != null)
            {
                Title = $"{paths.AppName} - {Path.GetFileName(x.FullPath)}";

                CurrentEditor = x as IEditor;
            }
            else
            {
                Title = $"{paths.AppName}";
            }

            UpdateBreadcrumbs();
        });

        _windowService.RegisterMenuItem(MenuPaths.View, new MenuItemModel("FindAll")
        {
            Header = "Find All",
            Command = new RelayCommand(() => OpenManager(GetMainView(), "All")),
            InputGesture = new KeyGesture(Key.T, PlatformHelper.ControlKey)
        }, new MenuItemModel("FindActions")
        {
            Header = "Find Actions",
            Command = new RelayCommand(() => OpenManager(GetMainView(), "Actions")),
            InputGesture = new KeyGesture(Key.P, PlatformHelper.ControlKey | KeyModifiers.Shift)
        }, new MenuItemModel("FindFiles")
        {
            Header = "Find Files",
            Command = new RelayCommand(() => OpenManager(GetMainView(), "Files")),
            InputGesture = new KeyGesture(Key.A, PlatformHelper.ControlKey | KeyModifiers.Shift)
        }, new MenuItemModel("FindSymbols")
        {
            Header = "Go to Symbol",
            Command = new RelayCommand(() => OpenManager(GetMainView(), "Symbols")),
            InputGesture = new KeyGesture(Key.O, PlatformHelper.ControlKey | KeyModifiers.Shift)
        });

        _windowService.RegisterMenuItem(MenuPaths.Code, new MenuItemModel("Undo")
        {
            Header = "Undo",
            Priority = -20,
            Icon = new IconModel("VsImageLib.Undo16X"),
            Command = new RelayCommand(() => MainDockService.CurrentDocument?.Undo?.Execute(null),
                () => MainDockService.CurrentDocument?.Undo != null)
        }, new MenuItemModel("Redo")
        {
            Header = "Redo",
            Priority = -19,
            Icon = new IconModel("VsImageLib.Redo16X"),
            Command = new RelayCommand(() => MainDockService.CurrentDocument?.Redo?.Execute(null),
                () => MainDockService.CurrentDocument?.Redo != null)
        });

        settingsService.GetSettingObservable<string>(ThemeManager.LayoutKey)
            .Subscribe(x => IsCompactLayout = x != ThemeManager.ClassicLayout);
        settingsService.GetSettingObservable<bool>(ThemeManager.TransparencyKey)
            .Subscribe(x => HasTransparencyEffects = x);

        MainMenu.WatchTreeChanges(AddMenuItem, (r, p) => RemoveMenuItem(r));

        Observable.FromEventPattern(ApplicationStateService.CurrentNotifications,
            nameof(ApplicationStateService.CurrentNotifications.CollectionChanged)).Subscribe(_ =>
        {
            OnPropertyChanged(nameof(NewNotificationsAvailable));
        });
    }

    public bool NewNotificationsAvailable => ApplicationStateService.CurrentNotifications.Any(x => !x.IsRead);
    
    public IMainDockService MainDockService { get; }
    public IApplicationStateService ApplicationStateService { get; }
    public IPaths Paths { get; }

    public ObservableCollection<MenuItemModel> TypeAssistanceQuickOptions { get; } = new();

    public string Title
    {
        get => _title;
        set => SetProperty(ref _title, value);
    }

    public IEditor? CurrentEditor
    {
        get => _currentEditor;
        private set
        {
            _currentEditorSubscriptionDisposable.Dispose();
            _currentEditorSubscriptionDisposable = new CompositeDisposable();

            SetProperty(ref _currentEditor, value);
            OnPropertyChanged(nameof(CurrentFileType));

            TypeAssistanceQuickOptions.Clear();

            if (_currentEditor is EditViewModel evm)
                evm.WhenValueChanged(x => x.TypeAssistance).Subscribe(x =>
                {
                    TypeAssistanceQuickOptions.Clear();
                    var quickOptions =
                        (CurrentEditor as EditViewModel)?.TypeAssistance?.GetTypeAssistanceQuickOptions();
                    if (quickOptions != null) TypeAssistanceQuickOptions.AddRange(quickOptions);
                }).DisposeWith(_currentEditorSubscriptionDisposable);
        }
    }

    /// <summary>
    ///     Type of the file in the current editor as shown in the status bar, e.g. VHD.
    /// </summary>
    public string? CurrentFileType => CurrentEditor?.Extension.TrimStart('.').ToUpperInvariant();

    /// <summary>
    ///     Popups of the main window are translucent and blur what is behind them.
    /// </summary>
    public bool HasTransparencyEffects
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>
    ///     True for the compact window layout, false for the classic one with separate menu and toolbar rows.
    /// </summary>
    public bool IsCompactLayout
    {
        get => _isCompactLayout;
        private set
        {
            if (MainDockService is MainDockService dockService) dockService.CanCollapseToolWindows = value;
            SetProperty(ref _isCompactLayout, value);
        }
    }

    /// <summary>
    ///     Location of the current document, starting with its project.
    /// </summary>
    public IReadOnlyList<BreadcrumbItem> Breadcrumbs
    {
        get => _breadcrumbs;
        private set => SetProperty(ref _breadcrumbs, value);
    }

    public ObservableCollection<OneWareUiExtension> ProjectSelectorExtension { get; }
    public ObservableCollection<OneWareUiExtension> CompactToolBarExtension { get; }
    public ObservableCollection<OneWareUiExtension> RoundToolBarExtension { get; }
    public ObservableCollection<OneWareUiExtension> LeftToolBarExtension { get; }
    
    public ObservableCollection<OneWareUiExtension> RightToolBarExtension { get; }
    public ObservableCollection<OneWareUiExtension> BottomRightExtension { get; }
    public ObservableCollection<MenuItemModel> MainMenu { get; }

    public RelayCommand MarkNotificationsReadCommand => new RelayCommand(() =>
    {
        foreach (var notification in ApplicationStateService.CurrentNotifications)
        {
            notification.IsRead = true;
        }
        
        OnPropertyChanged(nameof(NewNotificationsAvailable));
    });
    
    #region MainWindowButtons

    private Control GetMainView()
    {
        if (Application.Current!.ApplicationLifetime is ISingleViewApplicationLifetime isv)
            return isv.MainView ?? throw new NullReferenceException(nameof(isv.MainView));
        if (Application.Current!.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime icv)
            return icv.MainWindow ?? throw new NullReferenceException(nameof(icv.MainWindow));
        throw new Exception("MainView/MainWindow not found");
    }

    private void UpdateBreadcrumbs()
    {
        if (MainDockService.CurrentDocument is not { } document)
        {
            Breadcrumbs = [];
            return;
        }

        // Resolved late, the project explorer depends on services that are created after this view model
        var projects = ContainerLocator.Container.Resolve<IProjectExplorerService>()?.Projects;
        Breadcrumbs = BreadcrumbItem.Create(document.FullPath,
            projects?.Select(x => x.RootFolderPath) ?? []);
    }

    private void OpenManager(ILogical logical, string startTab)
    {
        if (_lastManagerWindow?.IsAttachedToVisualTree() ?? false)
        {
            var manager = _lastManagerWindow.DataContext as CommandManagerViewModel;
            if (manager == null) throw new NullReferenceException(nameof(manager));
            manager.SelectedTab = manager.Tabs.First(t => t.Title == startTab);
        }
        else
        {
            var manager = ContainerLocator.Container.Resolve<CommandManagerViewModel>((typeof(ILogical), logical));
            manager.SelectedTab = manager.Tabs.First(t => t.Title == startTab);
            _lastManagerWindow = new CommandManagerView
            {
                DataContext = manager
            };
            if (logical is Window window) CommandManagerPopup.Show(window, _lastManagerWindow);
            else _windowService.Show(_lastManagerWindow, null);
        }
    }

    private void AddMenuItem(MenuItemModel menuItem, string path = "")
    {
        if (menuItem.Command is not null)
            _applicationCommandService.RegisterCommand(new MenuItemApplicationCommand(menuItem, path));
    }

    private void RemoveMenuItem(MenuItemModel menuItem)
    {
        var removals = _applicationCommandService.ApplicationCommands.Where(x =>
            x is MenuItemApplicationCommand command && command.MenuItem == menuItem);
        _applicationCommandService.ApplicationCommands.RemoveMany(removals);
    }
    
    public void OpenCommandManager()
    {
        OpenManager(GetMainView(), "All");
    }

    public Task OpenSettingsDialogAsync()
    {
        return _windowService.ShowDialogAsync(new ApplicationSettingsView
        {
            DataContext = ContainerLocator.Container.Resolve<ApplicationSettingsViewModel>()
        });
    }

    public Task OpenPackageManagerAsync()
    {
        ContainerLocator.Container.Resolve<IPackageWindowService>()?.ShowExtensionManager();
        return Task.CompletedTask;
    }

    #endregion
}