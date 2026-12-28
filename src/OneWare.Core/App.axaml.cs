using System.Runtime.InteropServices;
using System.Reactive.Linq;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Notifications;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using AvaloniaEdit.Rendering;
using CommunityToolkit.Mvvm.Input;
using Dock.Controls.DeferredContentControl;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OneWare.ApplicationCommands.Services;
using OneWare.Core.Data;
using OneWare.Core.ModuleLogic;
using OneWare.Core.Services;
using OneWare.Core.ViewModels.DockViews;
using OneWare.Core.ViewModels.Windows;
using OneWare.Core.Views.Extensions;
using OneWare.Core.Views.Windows;
using OneWare.ErrorList;
using OneWare.Essentials.Commands;
using OneWare.Essentials.Enums;
using OneWare.Essentials.Helpers;
using OneWare.Essentials.LanguageService;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;
using OneWare.Essentials.ViewModels;
using OneWare.FolderProjectSystem;
using OneWare.ImageViewer;
using OneWare.Json;
using OneWare.LibraryExplorer;
using OneWare.Output;
using OneWare.ProjectExplorer;
using OneWare.ProjectSystem.Services;
using OneWare.SearchList;
using OneWare.Settings.ViewModels;
using OneWare.Settings.Views;
using OneWare.Toml;
using Serilog;
using Serilog.Events;
using Serilog.Sinks.SystemConsole.Themes;
using TextMateSharp.Grammars;
using ILogger = Microsoft.Extensions.Logging.ILogger;
using LoggerExtensions = OneWare.Essentials.Services.LoggerExtensions;

namespace OneWare.Core;

public class App : Application
{
    // Bundled in Assets/Fonts and registered as resources in Styles/Accents/Base.axaml; the first one is the default
    private static readonly string[] BundledEditorFonts = ["JetBrains Mono NL", "Fira Code", "Cascadia Mono"];

    private OneWareModuleManager? _moduleManager;
    private ModuleServiceRegistry? _moduleServiceRegistry;
    protected OneWareModuleCatalog ModuleCatalog { get; } = new();

    protected virtual string GetDefaultLayoutName => "Default";

    protected IServiceProvider Services => ContainerLocator.Current;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
#if DEBUG
        this.AttachDeveloperTools();
#endif

        Animation.RegisterCustomAnimator<string, CustomStringAnimator>();
    }

    protected virtual void RegisterServices(IServiceCollection services)
    {
        services.AddLogging(ConfigureLogging);
        services.AddSingleton<ILogger>(provider =>
            provider.GetRequiredService<ILoggerFactory>().CreateLogger("OneWare"));

        //Services
        services.AddSingleton<IBinaryCacheService, BinaryCacheService>();
        services.AddSingleton<IPluginService, PluginService>();
        services.AddSingleton<OnnxRuntimeBootstrapper>();
        services.AddSingleton<IOnnxRuntimeService, OnnxRuntimeService>();
        services.AddSingleton<IHttpService, HttpService>();
        services.AddSingleton<ISecretStore, SecretStore>();
        services.AddSingleton<IApplicationCommandService, ApplicationCommandService>();
        services.AddSingleton<IProjectManagerService, ProjectManagerService>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<ILanguageManager, LanguageManager>();
        services.AddSingleton<IEditorHoverService, EditorHoverService>();
        services.AddSingleton<IApplicationStateService, ApplicationStateService>();
        services.AddSingleton<IIpcCommandService, IpcCommandService>();
        services.AddSingleton<IMainDockService, MainDockService>();
        services.AddSingleton<IWindowService, WindowService>();
        services.AddSingleton<BackupService>();
        services.AddSingleton<IChildProcessService, ChildProcessService>();
        services.AddSingleton<IFileIconService, FileIconService>();
        services.AddSingleton<IEnvironmentService, EnvironmentService>();
        services.AddSingleton<IWelcomeScreenService>(provider =>
        {
            var service = new WelcomeScreenService();
            service.RegisterReceiver(provider.Resolve<WelcomeScreenViewModel>());

            return service;
        });

        //ViewModels - Singletons
        services.AddSingleton<WelcomeScreenViewModel>();
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<MainDocumentDockViewModel>();

        //ViewModels Transients
        services.AddTransient<EditViewModel>();
        services.AddTransient<ChangelogViewModel>();
        services.AddTransient<AboutViewModel>();

        //Windows
        services.AddSingleton<MainWindow>();
        services.AddSingleton<MainSingleView>();
    }

    protected virtual AvaloniaObject CreateShell()
    {
        //Register IDE Settings
        var settingsService = Services.Resolve<ISettingsService>();
        var paths = Services.Resolve<IPaths>();

        Name = paths.AppName;

        NativeMenu.SetMenu(this, new NativeMenu
        {
            Items =
            {
                new NativeMenuItem
                {
                    Header = $"About {Name}",
                    Command = new RelayCommand(() => Services.Resolve<IWindowService>().Show(
                        new AboutView
                        {
                            DataContext = Services.Resolve<AboutViewModel>()
                        }))
                },
                new NativeMenuItemSeparator(),
                new NativeMenuItem
                {
                    Header = "Settings",
                    Command = new AsyncRelayCommand(() => Services.Resolve<IWindowService>().ShowDialogAsync(
                        new ApplicationSettingsView
                        {
                            DataContext = Services.Resolve<ApplicationSettingsViewModel>()
                        }))
                }
            }
        });

        //General
        settingsService.RegisterSettingCategory("General", 0, "Material.ToggleSwitchOutline");
        //Editor settings
        settingsService.RegisterSettingCategory("Editor", 0, "BoxIcons.RegularCode");

        settingsService.RegisterSettingCategory("Tools", 0, "FeatherIcons.Tool");

        settingsService.RegisterSettingCategory("Languages", 0, "FluentIcons.ProofreadLanguageRegular");
        
        var onnxRuntimeOptions = OnnxRuntimeBootstrapper.GetOnnxRuntimeOptions(paths);

        settingsService.RegisterSetting("Tools", "ONNX Runtime", OnnxRuntimeBootstrapper.SettingSelectedRuntimeKey,
            new ComboBoxSetting("Runtime (restart required)", "onnxruntime-builtin", onnxRuntimeOptions.Cast<object>().ToArray())
            {
                MarkdownDocumentation = """
                                        **This setting requires a restart to be effective**
                                        
                                        - Select the runtime to use with ONNX. 
                                        - You can install additional runtimes using the package manager.
                                        - Every runtime offers different execution providers.
                                        """
            });

        // The selected runtime can be uninstalled or removed as unsupported between sessions.
        if (!onnxRuntimeOptions.Contains(settingsService.GetSettingValue<string>(OnnxRuntimeBootstrapper.SettingSelectedRuntimeKey)))
            settingsService.SetSettingValue(OnnxRuntimeBootstrapper.SettingSelectedRuntimeKey, "onnxruntime-builtin");

        var onnxRuntimeBootstrapper = Services.Resolve<OnnxRuntimeBootstrapper>();
        var selectedRuntime = settingsService.GetSettingValue<string>(OnnxRuntimeBootstrapper.SettingSelectedRuntimeKey);
        var initialExecutionProviders = onnxRuntimeBootstrapper.GetOnnxExecutionProviders(selectedRuntime);
        
        settingsService.RegisterSetting("Tools", "ONNX Runtime", OnnxRuntimeBootstrapper.SettingSelectedExecutionProviderKey,
            new AdvancedComboBoxSetting("Preferred Execution Provider", initialExecutionProviders.First(), initialExecutionProviders.Select(x => new AdvancedComboBoxOption()
            {
                Title = x.ToString(),
                Value = x
            }).ToArray())
            {
                MarkdownDocumentation = """
                                        Select the preferred execution provider to use with ONNX. 
                                        The options here are dependent on the above selected runtime.
                                        
                                        **Plugins can use this option, but may ignore it**
                                        """
            });

        void SyncOnnxExecutionProviders(string runtime)
        {
            if (settingsService.GetSetting(OnnxRuntimeBootstrapper.SettingSelectedExecutionProviderKey) is not AdvancedComboBoxSetting executionProviderSetting)
                return;

            var validProviders = onnxRuntimeBootstrapper.GetOnnxExecutionProviders(runtime);
            executionProviderSetting.Options = validProviders.Select(x => new AdvancedComboBoxOption
            {
                Title = x.ToString(),
                Value = x
            }).ToArray();

            var selectedExecutionProvider = settingsService.GetSettingValue<OnnxExecutionProvider>(OnnxRuntimeBootstrapper.SettingSelectedExecutionProviderKey);
            executionProviderSetting.Value = validProviders.Contains(selectedExecutionProvider)
                ? selectedExecutionProvider
                : validProviders.FirstOrDefault();
        }

        settingsService.GetSettingObservable<string>(OnnxRuntimeBootstrapper.SettingSelectedRuntimeKey)
            .Subscribe(SyncOnnxExecutionProviders);
        
        settingsService.RegisterSetting("Tools", "ONNX Runtime", OnnxRuntimeBootstrapper.SettingOpenVinoDeviceKey,
            new ComboBoxSetting("OpenVINO Device", "GPU", ["GPU", "NPU", "CPU"])
            {
                IsVisibleObservable = settingsService
                    .GetSettingObservable<OnnxExecutionProvider>(OnnxRuntimeBootstrapper.SettingSelectedExecutionProviderKey)
                    .Select(provider => provider == OnnxExecutionProvider.OpenVino)
                    .StartWith(settingsService.GetSettingValue<OnnxExecutionProvider>(OnnxRuntimeBootstrapper.SettingSelectedExecutionProviderKey) == OnnxExecutionProvider.OpenVino),
                MarkdownDocumentation = """
                                        Select the target OpenVINO device. 
                                        Valid options are `GPU`, `NPU` and `CPU`.
                                        """
            });

        settingsService.RegisterSetting("Editor", "Appearance", "Editor_FontFamily",
            new ComboBoxSetting("Editor Font Family", BundledEditorFonts[0], BundledEditorFonts.Cast<object>().ToArray())
            {
                HoverDescription = "Bundled fonts are listed first, followed by the monospace fonts installed on this system"
            });

        settingsService.RegisterSetting("Editor", "Appearance", "Editor_FontSize",
            new ComboBoxSetting("Font Size", 15, Enumerable.Range(10, 30).Cast<object>().ToArray()));

        settingsService.RegisterSetting("Editor", "Appearance", "Editor_SyntaxTheme_Dark",
            new ComboBoxSetting("Editor Theme Dark", ThemeName.DarkPlus,
                Enum.GetValues<ThemeName>().Cast<object>().ToArray())
            {
                HoverDescription = "Sets the theme for Syntax Highlighting in Dark Mode"
            });

        settingsService.RegisterSetting("Editor", "Appearance", "Editor_SyntaxTheme_Light",
            new ComboBoxSetting("Editor Theme Light", ThemeName.LightPlus,
                Enum.GetValues<ThemeName>().Cast<object>().ToArray())
            {
                HoverDescription = "Sets the theme for Syntax Highlighting in Light Mode"
            });

        settingsService.RegisterSetting("Editor", "Formatting", "Editor_UseAutoFormatting",
            new CheckBoxSetting("Use Auto Formatting", true));

        settingsService.RegisterSetting("Editor", "Formatting", "Editor_UseAutoBracket",
            new CheckBoxSetting("Use Auto Bracket", true));

        settingsService.RegisterSetting("Editor", "Formatting", "Editor_UseSpaces",
            new CheckBoxSetting("Use Spaces Instead of Tabs", true)
            {
                HoverDescription = "Insert spaces when pressing Tab"
            });

        settingsService.RegisterSetting("Editor", "Formatting", "Editor_IndentationSize",
            new ComboBoxSetting("Indentation Size", 4, new object[] { 1, 2, 3, 4, 6, 8 })
            {
                HoverDescription = "Number of spaces per indentation level"
            });

        settingsService.RegisterSetting("Editor", "Folding", "Editor_UseFolding",
            new CheckBoxSetting("Use Folding", true)
            {
                HoverDescription = "Use Folding in Editor"
            });

        settingsService.RegisterSetting("Editor", "Backups", BackupService.KeyBackupServiceEnable,
            new CheckBoxSetting("Use Automatic Backups",
                ApplicationLifetime is IClassicDesktopStyleApplicationLifetime)
            {
                HoverDescription = "Use Automatic Backups in case the IDE crashes"
            });
        settingsService.RegisterSetting("Editor", "Backups", BackupService.KeyBackupServiceInterval,
            new ComboBoxSetting("Auto backup interval (s)", 30, new object[] { 5, 10, 15, 30, 60, 120 })
            {
                HoverDescription = "Interval the IDE uses to save files for backup"
            });

        settingsService.RegisterSetting("Editor", "External Changes", "Editor_DetectExternalChanges",
            new CheckBoxSetting("Detect external changes", true)
            {
                HoverDescription = "Detects changes that happen outside of the IDE"
            });
        settingsService.RegisterSetting("Editor", "External Changes", "Editor_NotifyExternalChanges",
            new CheckBoxSetting("Notify external changes", false)
            {
                HoverDescription = "Asks before a file that was changed outside of the IDE is reloaded. Files with unsaved changes always ask."
            });

        //TypeAssistance

        settingsService.RegisterSetting("Editor", "Assistance", "TypeAssistance_EnableHover",
            new CheckBoxSetting("Enable Hover Information", true)
            {
                HoverDescription = "Enable Hover Information"
            });
        settingsService.RegisterSetting("Editor", "Assistance", "TypeAssistance_EnableAutoCompletion",
            new CheckBoxSetting("Enable Code Suggestions", true)
            {
                HoverDescription = "Enable completion suggestions"
            });
        settingsService.RegisterSetting("Editor", "Assistance", "TypeAssistance_EnableAutoFormatting",
            new CheckBoxSetting("Enable Auto Formatting", true)
            {
                HoverDescription = "Enable automatic formatting"
            });

        settingsService.RegisterSetting("Editor", "Assistance", "TypeAssistance_DisableLargeFile_Min",
            new SliderSetting("Disable Assistance for Large Files", 1000000, 50000, 10000000, 1000)
            {
                MarkdownDocumentation =
                    "If a document is larger than the specified amount of chars, assistance will be disabled for performance reasons"
            });

        var windowService = Services.Resolve<IWindowService>();
        var commandService = Services.Resolve<IApplicationCommandService>();

        windowService.RegisterMenuItem(MenuPaths.Main, new MenuItemModel("Help")
        {
            Header = "Help",
            Priority = 1000
        });
        windowService.RegisterMenuItem(MenuPaths.Main, new MenuItemModel("Code")
        {
            Header = "Code",
            Priority = 100
        });
        windowService.RegisterMenuItem(MenuPaths.Help, new MenuItemModel("Changelog")
        {
            Header = "Changelog",
            Icon = new IconModel("VsImageLib2019.StatusUpdateGrey16X"),
            Command = new RelayCommand(() => windowService.Show(new ChangelogView
            {
                DataContext = Services.Resolve<ChangelogViewModel>()
            }))
        });
        windowService.RegisterMenuItem(MenuPaths.Help, new MenuItemModel("About")
        {
            Header = $"About {paths.AppName}",
            Command = new RelayCommand(() => windowService.Show(new AboutView
            {
                DataContext = Services.Resolve<AboutViewModel>()
            }))
        });
#if DEBUG
        windowService.RegisterMenuItem(MenuPaths.Help, new MenuItemModel("StyleGallery")
        {
            Header = "Style Gallery",
            Command = new RelayCommand(() => windowService.Show(new StyleGalleryView()))
        });
#endif
        windowService.RegisterMenuItem(MenuPaths.Main, new MenuItemModel("Extras")
        {
            Header = "Extras",
            Priority = 900
        });
        windowService.RegisterMenuItem(MenuPaths.Extras, new MenuItemModel("Settings")
        {
            Header = "Settings",
            Icon = new IconModel("Material.SettingsOutline"),
            Command = new AsyncRelayCommand(() => windowService.ShowDialogAsync(new ApplicationSettingsView
            {
                DataContext = Services.Resolve<ApplicationSettingsViewModel>()
            }))
        });
        windowService.RegisterMenuItem(MenuPaths.Code, new MenuItemModel("Format")
        {
            Header = "Format",
            Icon = new IconModel("BoxIcons.RegularCode"),
            Command = new RelayCommand(
                () => (Services.Resolve<IMainDockService>().CurrentDocument as EditViewModel)?.Format(),
                () => Services.Resolve<IMainDockService>().CurrentDocument is EditViewModel),
            InputGesture = new KeyGesture(Key.Enter, KeyModifiers.Control | KeyModifiers.Alt)
        });
        windowService.RegisterMenuItem(MenuPaths.Code, new MenuItemModel("Comment Selection")
        {
            Header = "Comment Selection",
            Icon = new IconModel("VsImageLib.CommentCode16X"),
            Command = new RelayCommand(
                () => (Services.Resolve<IMainDockService>().CurrentDocument as EditViewModel)?.TypeAssistance
                    ?.Comment(),
                () => Services.Resolve<IMainDockService>().CurrentDocument is EditViewModel
                {
                    TypeAssistance: not null
                }),
            InputGesture = new KeyGesture(Key.K, KeyModifiers.Control | KeyModifiers.Shift)
        });
        windowService.RegisterMenuItem(MenuPaths.Code, new MenuItemModel("Uncomment Selection")
        {
            Header = "Uncomment Selection",
            Icon = new IconModel("VsImageLib.UncommentCode16X"),
            Command = new RelayCommand(
                () => (Services.Resolve<IMainDockService>().CurrentDocument as EditViewModel)?.TypeAssistance
                    ?.Uncomment(),
                () => Services.Resolve<IMainDockService>().CurrentDocument is EditViewModel
                {
                    TypeAssistance: not null
                }),
            InputGesture = new KeyGesture(Key.L, KeyModifiers.Control | KeyModifiers.Shift)
        });

        windowService.RegisterMenuItem(MenuPaths.File, new MenuItemModel("Save")
        {
            Command = new AsyncRelayCommand(
                () => Services.Resolve<IMainDockService>().CurrentDocument!.SaveAsync(),
                () => Services.Resolve<IMainDockService>().CurrentDocument is not null),
            Header = "Save Current",
            InputGesture = new KeyGesture(Key.S, PlatformHelper.ControlKey),
            Icon = new IconModel("VsImageLib.Save16XMd")
        });

        windowService.RegisterMenuItem(MenuPaths.File, new MenuItemModel("Save All")
        {
            Command = new RelayCommand(() =>
            {
                foreach (var file in Services.Resolve<IMainDockService>().OpenFiles.Values.Where(x => x.IsDirty).ToArray())
                    _ = file.SaveAsync();
            }),
            Header = "Save All",
            InputGesture = new KeyGesture(Key.S, PlatformHelper.ControlKey | KeyModifiers.Shift),
            Icon = new IconModel("VsImageLib.SaveAll16X")
        });
        windowService.RegisterMenuItem(MenuPaths.File, new MenuItemModel("Close Tab")
        {
            Command = new AsyncRelayCommand(
                () => { var dockService = Services.Resolve<IMainDockService>(); return dockService.CloseFileAsync(dockService.CurrentDocument!.FullPath); },
                () => Services.Resolve<IMainDockService>().CurrentDocument is not null),
            Header = "Close Tab",
            InputGesture = new KeyGesture(Key.W, PlatformHelper.ControlKey),
            Icon = new IconModel("MaterialDesign.Close")
        });
        windowService.RegisterMenuItem(MenuPaths.File, new MenuItemModel("exit")
        {
            Command = new RelayCommand(() =>
            {
                if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                {
                    desktop.MainWindow?.Close();
                }
            }),
            Header = "Exit",
            InputGesture = new KeyGesture(Key.X, PlatformHelper.ControlKey | KeyModifiers.Shift),
            Icon = new IconModel("VsImageLib.Exit")
        });

        var applicationCommandService = Services.Resolve<IApplicationCommandService>();

        applicationCommandService.RegisterCommand(new SimpleApplicationCommand("Activate light theme",
            () =>
            {
                settingsService.SetSettingValue("General_SelectedTheme", "Light");
                settingsService.Save(paths.SettingsPath);
            },
            () => settingsService.GetSettingValue<string>("General_SelectedTheme") != "Light"));

        applicationCommandService.RegisterCommand(new SimpleApplicationCommand("Activate dark theme",
            () =>
            {
                settingsService.SetSettingValue("General_SelectedTheme", "Dark");
                settingsService.Save(paths.SettingsPath);
            },
            () => settingsService.GetSettingValue<string>("General_SelectedTheme") != "Dark"));

        applicationCommandService.RegisterCommand(new SimpleApplicationCommand("Follow system theme",
            () =>
            {
                settingsService.SetSettingValue(ThemeManager.ThemeKey, "System");
                settingsService.Save(paths.SettingsPath);
            },
            () => settingsService.GetSettingValue<string>(ThemeManager.ThemeKey) != "System"));

        foreach (var layout in new[] { ThemeManager.CompactLayout, ThemeManager.ClassicLayout })
            applicationCommandService.RegisterCommand(new SimpleApplicationCommand(
                $"Use {layout.ToLowerInvariant()} window layout",
                () =>
                {
                    settingsService.SetSettingValue(ThemeManager.LayoutKey, layout);
                    settingsService.Save(paths.SettingsPath);
                },
                () => settingsService.GetSettingValue<string>(ThemeManager.LayoutKey) != layout));
        
        applicationCommandService.RegisterCommand(new SimpleApplicationCommand("Restart",
            () =>
            {
                _ = Services.Resolve<IApplicationStateService>().TryRestartAsync();
            }));

        EditorApplicationCommands.Register(applicationCommandService);

        var welcomeScreenService = Services.Resolve<IWelcomeScreenService>();

        welcomeScreenService.RegisterItemToWalkthrough("fundamentals",
            new WelcomeScreenWalkthroughItem("fundamentals", "Create Your First FPGA Project",
                "Step-by-step guide for FPGA development",
                new RelayCommand(() =>
                {
                    PlatformHelper.OpenHyperLink("https://one-ware.com/docs/studio/fpga-guides/create-project");
                }))
            {
                Icon = new IconModel("FluentIconsFilled.LightbulbFilled")
            });

        welcomeScreenService.RegisterItemToWalkthrough("getstarted_oneai",
            new WelcomeScreenWalkthroughItem("getstarted_oneai", "Get Started with ONE AI",
                "Quick start guide to train and deploy your first AI model",
                new RelayCommand(() =>
                {
                    PlatformHelper.OpenHyperLink("https://one-ware.com/docs/one-ai/getting-started/quick-start-guide");
                }))
            {
                Icon = new IconModel("AI_Img")
            });

        //AvaloniaEdit Hyperlink support
        VisualLineLinkText.OpenUriEvent.AddClassHandler<Window>((window, args) =>
        {
            var link = args.Uri.ToString();
            PlatformHelper.OpenHyperLink(link);
        });

        StyledElement shell;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime)
        {
            var mainWindow = Services.Resolve<MainWindow>();
            mainWindow.Closing += (o, i) =>
            {
                var applicationStateService = Services.Resolve<IApplicationStateService>();

                if (!applicationStateService.ShutdownComplete)
                {
                    i.Cancel = true;
                    _ = applicationStateService.TryShutdownAsync();
                }
            };

            shell = mainWindow;
        }
        else
        {
            shell = Services.Resolve<MainSingleView>();
        }

        shell.DataContext = Services.Resolve<MainWindowViewModel>();

        return shell;
    }

    protected virtual void ConfigureModuleCatalog(OneWareModuleCatalog moduleCatalog)
    {
        moduleCatalog.AddModule<SearchListModule>();
        moduleCatalog.AddModule<ErrorListModule>();
        moduleCatalog.AddModule<OutputModule>();
        moduleCatalog.AddModule<ProjectExplorerModule>();
        moduleCatalog.AddModule<LibraryExplorerModule>();
        moduleCatalog.AddModule<FolderProjectSystemModule>();
        moduleCatalog.AddModule<ImageViewerModule>();
        moduleCatalog.AddModule<JsonModule>();
        moduleCatalog.AddModule<TomlModule>();
    }

    protected virtual string GetLogFilePath()
    {
        return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");
    }

    protected virtual void ConfigureLogging(ILoggingBuilder builder)
    {
        var logPath = GetLogFilePath();
        if (!string.IsNullOrWhiteSpace(logPath))
            Directory.CreateDirectory(logPath);

        var onewareTheme = new SystemConsoleTheme(new Dictionary<ConsoleThemeStyle, SystemConsoleThemeStyle>
        {
            // Main message text
            [ConsoleThemeStyle.Text] = new() { Foreground = ConsoleColor.Cyan },

            // Template / boilerplate
            [ConsoleThemeStyle.SecondaryText] = new() { Foreground = ConsoleColor.DarkGray },
            [ConsoleThemeStyle.TertiaryText] = new() { Foreground = ConsoleColor.DarkGray },

            // Literals / scalars
            [ConsoleThemeStyle.String] = new() { Foreground = ConsoleColor.Gray },
            [ConsoleThemeStyle.Number] = new() { Foreground = ConsoleColor.Gray },
            [ConsoleThemeStyle.Boolean] = new() { Foreground = ConsoleColor.Gray },
            [ConsoleThemeStyle.Null] = new() { Foreground = ConsoleColor.Gray },
            [ConsoleThemeStyle.Scalar] = new() { Foreground = ConsoleColor.Gray },

            // Property names
            [ConsoleThemeStyle.Name] = new() { Foreground = ConsoleColor.Gray },

            // Invalid output
            [ConsoleThemeStyle.Invalid] = new() { Foreground = ConsoleColor.Red },

            // Log levels (your requirements)
            [ConsoleThemeStyle.LevelVerbose] = new() { Foreground = ConsoleColor.Gray }, // brown
            [ConsoleThemeStyle.LevelDebug] = new() { Foreground = ConsoleColor.DarkYellow },
            [ConsoleThemeStyle.LevelInformation] = new() { Foreground = ConsoleColor.DarkCyan },
            [ConsoleThemeStyle.LevelWarning] = new() { Foreground = ConsoleColor.Yellow },
            [ConsoleThemeStyle.LevelError] = new() { Foreground = ConsoleColor.Red },
            [ConsoleThemeStyle.LevelFatal] = new() { Foreground = ConsoleColor.Magenta }
        });

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("System", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.File(
                Path.Combine(logPath, "log-.txt"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7,
                shared: true
            )
            .WriteTo.Console(
                theme: onewareTheme
            )
            .CreateLogger();

        builder.ClearProviders();
        builder.AddSerilog(Log.Logger, true);
    }

    protected virtual void LoadStartupPlugins()
    {
    }

    /// <summary>
    ///     Optional window shown while the application initializes (desktop only).
    ///     Return null to show the main window directly after initialization.
    /// </summary>
    protected virtual Window? CreateSplashWindow()
    {
        return null;
    }

    /// <summary>
    ///     Called once services, modules and the shell are initialized, right before content is loaded.
    ///     Use this instead of code after <c>base.OnFrameworkInitializationCompleted()</c>, since initialization
    ///     may run deferred while a splash window is visible.
    /// </summary>
    protected virtual void OnInitializationCompleted()
    {
    }

    public override void OnFrameworkInitializationCompleted()
    {
        StartupTimer.Mark("Avalonia framework initialized");

        var splashWindow = ApplicationLifetime is IClassicDesktopStyleApplicationLifetime
            ? CreateSplashWindow()
            : null;

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && splashWindow != null)
        {
            desktop.MainWindow = splashWindow;
            splashWindow.Show();

            var initialized = false;

            void RunDeferredInitialization()
            {
                if (initialized) return;
                initialized = true;

                try
                {
                    InitializeApplication();
                }
                finally
                {
                    if (desktop.MainWindow is { } mainWindow && mainWindow != splashWindow)
                        mainWindow.Show();

                    splashWindow.Close();
                }
            }

            // Wait until the splash window has been committed for rendering, then run the heavy initialization.
            // The timer is a fallback in case no frame is rendered (e.g. window not mapped).
            splashWindow.RequestAnimationFrame(_ =>
                Dispatcher.UIThread.Post(RunDeferredInitialization, DispatcherPriority.Background));
            DispatcherTimer.RunOnce(RunDeferredInitialization, TimeSpan.FromMilliseconds(500));
        }
        else
        {
            InitializeApplication();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void InitializeApplication()
    {
        StartupTimer.Mark("Initialization started");

        DeferredContentPresentationSettings.BudgetMode = DeferredContentPresentationBudgetMode.ItemCount;
        DeferredContentPresentationSettings.MaxPresentationsPerPass = 1000;
        DeferredContentPresentationSettings.InitialDelay = TimeSpan.Zero;
        DeferredContentPresentationSettings.FollowUpDelay = TimeSpan.Zero;
        DeferredContentPresentationSettings.RevealDuration = TimeSpan.Zero;
        
        var services = new ServiceCollection();

        services.AddSingleton(ModuleCatalog);
        RegisterServices(services);

        ConfigureModuleCatalog(ModuleCatalog);

        _moduleManager = new OneWareModuleManager(ModuleCatalog);
        services.AddSingleton(_moduleManager);
        _moduleManager.RegisterModuleServices(services);

        _moduleServiceRegistry = new ModuleServiceRegistry();
        _moduleServiceRegistry.AddServiceTypes(services);
        services.AddSingleton(_moduleServiceRegistry);

        services.AddSingleton<ICompositeServiceProvider>(sp =>
            new CompositeServiceProvider(
                sp,
                sp.GetRequiredService<ModuleServiceRegistry>()));
        
        var provider = services.BuildServiceProvider();
        var compositeProvider = provider.Resolve<ICompositeServiceProvider>();
        
        ContainerLocator.SetContainer(compositeProvider);
        StartupTimer.Mark("Services registered");

        var logger = compositeProvider.GetRequiredService<ILogger>();
        _moduleManager.SetLogger(logger);

        logger.LogInformation(
            $"App Started: {Global.VersionCode} OS: {RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}");

        compositeProvider.Resolve<OnnxRuntimeBootstrapper>().Initialize();
        StartupTimer.Mark("ONNX runtime initialized");

        LoadStartupPlugins();
        StartupTimer.Mark("Startup plugins loaded");

        var shell = CreateShell();
        StartupTimer.Mark("Shell created");
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktopLifetime &&
            shell is Window shellWindow)
            desktopLifetime.MainWindow = shellWindow;
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleViewLifetime &&
                 shell is Control shellView)
            singleViewLifetime.MainView = shellView;

        _moduleManager.InitializeModules(compositeProvider);
        StartupTimer.Mark("Modules initialized");

        Dispatcher.UIThread.UnhandledException += (s, e) => { Console.WriteLine($"Unhandled: {e.Exception}"); };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime)
        {
            var mainWindow = Services.Resolve<MainWindow>();
            mainWindow.NotificationManager = new WindowNotificationManager(mainWindow)
            {
                Position = NotificationPosition.TopRight,
                // Below the top bar and next to the tool window strip
                Margin = new Thickness(0, 48, 32, 0),
                BorderThickness = new Thickness(0),
                MaxItems = 3
            };
        }

        Services.Resolve<IApplicationCommandService>().LoadKeyConfiguration();

        Services.Resolve<IThemeService>().ActualThemeChanges.Subscribe(_ =>
        {
            TypeAssistanceIconStore.Instance.Load();
        });

        Services.Resolve<ILogger>().Log("Framework initialization complete!");
        Services.Resolve<BackupService>().LoadAutoSaveFile();
        Services.Resolve<IMainDockService>().LoadLayout(GetDefaultLayoutName);
        StartupTimer.Mark("Layout loaded");
        Services.Resolve<WelcomeScreenViewModel>().LoadRecentProjects();
        Services.Resolve<BackupService>().Init();

        LoggerExtensions.LayoutLoaded = true;

        Services.Resolve<ISettingsService>().GetSettingObservable<string>("Editor_FontFamily").Subscribe(x =>
        {
            if (!string.IsNullOrWhiteSpace(x) && BundledEditorFonts.Contains(x) &&
                this.TryFindResource(x, out var resourceFont) && resourceFont is FontFamily bundledFont)
                Resources["EditorFont"] = bundledFont;
            else if (!string.IsNullOrWhiteSpace(x) && FontManager.Current.SystemFonts.Contains(x))
                Resources["EditorFont"] = new FontFamily(x);
            else
                // Fonts that are no longer bundled or installed (e.g. IntelOne Mono) fall back to the default
                Resources["EditorFont"] = this.FindResource(BundledEditorFonts[0]);
        });
        _ = AddInstalledMonospaceFontsAsync();

        Services.Resolve<ISettingsService>().GetSettingObservable<int>("Editor_FontSize").Subscribe(x =>
        {
            Resources["EditorFontSize"] = (double)x;
        });

        OnInitializationCompleted();

        ScheduleBinaryCacheCleanup();

        _ = LoadContentAsync();
        StartupTimer.Mark("Content loading started");

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } shownWindow })
            shownWindow.Opened += ReportStartupTimings;
        else
            Dispatcher.UIThread.Post(() => StartupTimer.Report(Services.Resolve<ILogger>()),
                DispatcherPriority.Background);
    }

    private void ScheduleBinaryCacheCleanup()
    {
        if (PlatformHelper.Platform is PlatformId.Wasm) return;

        var binaryCacheService = Services.Resolve<IBinaryCacheService>();
        var logger = Services.Resolve<ILogger>();

        _ = Task.Run(async () =>
        {
            try
            {
                // Keep IO away from the startup phase
                await Task.Delay(TimeSpan.FromSeconds(15));
                binaryCacheService.CleanupUnusedEntries();
            }
            catch (Exception e)
            {
                logger.LogDebug(e, "Binary cache cleanup failed");
            }
        });
    }

    private async Task AddInstalledMonospaceFontsAsync()
    {
        if (PlatformHelper.Platform is PlatformId.Wasm) return;
        if (Services.Resolve<ISettingsService>().GetSetting("Editor_FontFamily") is not ComboBoxSetting setting) return;

        var fontManager = FontManager.Current;
        var logger = Services.Resolve<ILogger>();

        try
        {
            // Loading every system typeface takes a moment, so keep it off the UI thread and out of the startup phase
            await Task.Delay(TimeSpan.FromSeconds(5));
            var installed = await Task.Run(() => fontManager.SystemFonts
                .Select(x => x.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(x => !BundledEditorFonts.Contains(x, StringComparer.OrdinalIgnoreCase) && IsMonospace(fontManager, x))
                .ToArray());

            // Some systems split weights / widths into separate families ("Noto Sans Mono Condensed Black"), keep the base family
            var families = installed
                .Where(x => !installed.Any(y => x.Length > y.Length && x.StartsWith(y + " ", StringComparison.OrdinalIgnoreCase)))
                .Order(StringComparer.OrdinalIgnoreCase);

            setting.Options = BundledEditorFonts.Concat(families).Cast<object>().ToArray();
        }
        catch (Exception e)
        {
            logger.LogDebug(e, "Listing installed monospace fonts failed");
        }
    }

    private static bool IsMonospace(FontManager fontManager, string familyName)
    {
        try
        {
            // The fixed pitch flag is unreliable (set by emoji / CJK fonts, missing in some code fonts), so compare the
            // advances of a few Latin glyphs instead; symbol fonts without letters are skipped as well
            if (!fontManager.TryGetGlyphTypeface(new Typeface(familyName), out var glyphTypeface) ||
                !glyphTypeface.FamilyName.Equals(familyName, StringComparison.OrdinalIgnoreCase))
                return false;

            var map = glyphTypeface.CharacterToGlyphMap;
            var glyphs = "iMW0_".Select(c => map.GetGlyph(c)).ToArray();
            if (glyphs.Any(x => x == 0)) return false;

            var advances = new ushort[glyphs.Length];
            if (!glyphTypeface.TryGetHorizontalGlyphAdvances(glyphs, advances)) return false;

            return advances[0] > 0 && advances.All(x => x == advances[0]);
        }
        catch
        {
            return false;
        }
    }

    private void ReportStartupTimings(object? sender, EventArgs e)
    {
        if (sender is Window window)
        {
            window.Opened -= ReportStartupTimings;
            StartupTimer.Mark("Main window opened");
            window.RequestAnimationFrame(_ =>
            {
                StartupTimer.Mark("First frame");
                StartupTimer.Report(Services.Resolve<ILogger>());
            });
        }
    }

    protected virtual Task LoadContentAsync()
    {
        //This is an macOS only feature. On Linux and macOS, we use a different method with file locks inside the Program.cs
        if (this.TryGetFeature<IActivatableLifetime>(out var events))
            events.Activated += (_, args) =>
            {
                if (args is ProtocolActivatedEventArgs { Kind: ActivationKind.OpenUri } protocolArgs)
                    Services.Resolve<IApplicationStateService>().ExecuteUrlLaunchActions(protocolArgs.Uri);
                else if (args is ProtocolActivatedEventArgs { Kind: ActivationKind.File } launchArgs)
                    Services.Resolve<IApplicationStateService>().ExecutePathLaunchActions(launchArgs.Uri.ToString());
            };

        if (Environment.GetEnvironmentVariable("ONEWARE_OPEN_URL") is { } url)
        {
            var uri = new Uri(url);
            Services.Resolve<IApplicationStateService>().ExecuteUrlLaunchActions(uri);
        }

        Services.Resolve<IApplicationStateService>()
            .ExecuteAutoLaunchActions(Environment.GetEnvironmentVariable("ONEWARE_AUTOLAUNCH"));

        return Task.CompletedTask;
    }
}
