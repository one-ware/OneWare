# OneWare Plugin Developer Guide

This document explains the plugin architecture, the OneWare.Essentials interfaces you can depend on,
and how UniversalFpgaProject support is wired so you can extend it safely.

## Quick start

1) Create a plugin with `dotnet new oneware.extension -o MyCompany.MyPlugin` (install the templates once with
   `dotnet new install OneWare.Templates`), or a class library that uses [`OneWare.Plugin.Sdk`](#oneware-plugin-sdk).
2) Implement a GUI module by deriving from `OneWare.Essentials.Services.OneWareModuleBase`.
3) Optionally implement a CLI module by deriving from `OneWare.Essentials.Services.OneWareCliModuleBase`.
4) Start OneWare Studio with your plugin: `dotnet run --project src/MyCompany.MyPlugin`.
5) Create the release files with `dotnet build -c Release -t:PackPlugin` and publish them for the package manager.

Minimal module example:

```csharp
using Microsoft.Extensions.DependencyInjection;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;

namespace MyCompany.MyPlugin;

public sealed class MyPluginModule : OneWareModuleBase
{
    public override void RegisterServices(IServiceCollection services)
    {
        // Optional: register your own services here.
    }

    public override void Initialize(IServiceProvider serviceProvider)
    {
        serviceProvider.Resolve<IProjectExplorerService>()
            .RegisterConstructContextMenu((selected, items) =>
            {
                if (selected is [IProjectFile])
                    items.Add(new MenuItemModel("MyAction") { Header = "My Action" });
            });
    }
}
```

Minimal CLI module example:

```csharp
using System.CommandLine;
using OneWare.Essentials.Services;

namespace MyCompany.MyPlugin;

public sealed class MyPluginCliModule : OneWareCliModuleBase
{
    public override IReadOnlyList<Command> RegisterCommands(IServiceProvider serviceProvider)
    {
        var helloCommand = new Command("myplugin", "Commands for MyPlugin");
        var pingCommand = new Command("ping", "Simple health check");

        pingCommand.SetAction((_, _) =>
        {
            Console.WriteLine("pong");
            return Task.FromResult(0);
        });

        helloCommand.Subcommands.Add(pingCommand);
        return [helloCommand];
    }
}
```

### OneWare Plugin SDK

`OneWare.Plugin.Sdk` is an MSBuild SDK for plugin repositories. It sets the project defaults (`net11.0`, nullable,
compiled bindings), references OneWare and the packages it ships, writes the manifest, starts Studio with the plugin and
creates the release files. It is imported once per repository in `Directory.Build.props` and `Directory.Build.targets`
(see [its README](../src/OneWare.Plugin.Sdk/README.md) for both files). `global.json` pins the version, which is
also the OneWare version the plugin is built against:

```json
{ "msbuild-sdks": { "OneWare.Plugin.Sdk": "2027.1.0" } }
```

A plugin project only contains what is specific to it:

```xml
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <Version>1.0.0</Version>
        <EnableDynamicLoading>true</EnableDynamicLoading>
    </PropertyGroup>
    <ItemGroup>
        <OneWareReference Include="OneWare.UniversalFpgaProjectSystem"/>
    </ItemGroup>
</Project>
```

| Item | Use for |
|---|---|
| `OneWareReference` | OneWare assemblies. `OneWare.Essentials` is added to plugins automatically |
| `HostPackageReference` | Third-party packages OneWare Studio ships (Avalonia, SkiaSharp, Jint, ...), without a version. Only needed in projects without an `OneWareReference`, which brings them along |
| `PackageReference` | Everything else. It is shipped with the plugin |

Files the host already has are never copied into the plugin, even when another package depends on them.

**Changing OneWare and a plugin together (source mode).** Set `OneWareSourcePath` to an OneWare checkout in
`OneWare.local.props`, which should be git-ignored:

```xml
<Project>
    <PropertyGroup>
        <OneWareSourcePath>$(MSBuildThisFileDirectory)../OneWare</OneWareSourcePath>
    </PropertyGroup>
</Project>
```

The references are now project references: a change in OneWare is available in the plugin with the next build, without
publishing a NuGet package. CI and releases use the published packages because the file is not committed.

**Running.** `dotnet run` (or F5 in an IDE that supports `dotnet run` projects) starts Studio with the plugin: in source
mode from the checkout, otherwise the `OneWareStudio` on the `PATH` or in `OneWareStudioPath`. The plugin replaces an
installed version with the same id for this session, the installed files are not touched. Arguments after `--` are
passed to Studio, so CLI commands can be tested the same way: `dotnet run --project src/MyPlugin -- myplugin ping`.

**Releasing.** `dotnet build -c Release -t:PackPlugin` writes `<id>_<version>_<target>.zip`, `oneware-plugin.json` and
`compatibility.txt` to `bin/plugin/`. Add `-r <rid>` for a plugin with platform-specific files, otherwise the target is
`all`. Upload `compatibility.txt` as well: OneWare Studio 1.x reads it and sees that it cannot use this version.
To process the assemblies between build and packaging (for example with an obfuscator), build first and then run
`dotnet msbuild -t:WritePluginReleaseFiles` with the same configuration and RID.

| Property | Effect |
|---|---|
| `OneWarePluginId` | Package id of the plugin, default is the assembly name |
| `OneWareSourcePath` | OneWare checkout for source mode |
| `OneWareStudioPath` | Studio executable for `dotnet run` |
| `OneWareRunArguments` | Additional Studio arguments for `dotnet run`, for example `--oneware-appdata-dir` for separate settings |
| `OneWareRunModules` | Folders of more plugins to load with `dotnet run`, separated by `;` |
| `HostPackagesPrivate` | `true` copies host packages to the output, for libraries that also run without Studio. Default for tests |
| `PluginPackageDirectory`, `PluginContentDirectory`, `PluginTarget` | Output folder, folder to zip and target name of `PackPlugin` |
| `AllowSourceRelease` | Allows `PackPlugin` in source mode for test builds |

| Code | Meaning |
|---|---|
| `OWP001` | `OneWareSourcePath` is not an OneWare checkout |
| `OWP002` | `HostPackageReference` to a package OneWare Studio does not ship, use `PackageReference` |
| `OWP003` | `PackPlugin` in source mode. The result could need APIs no released Studio has |
| `OWP004` | The folder to zip contains no `oneware-plugin.json` |
| `OWP005` | A package needs a newer version of a host package than Studio ships, the plugin would fail to load |

### Plugin manifest (oneware-plugin.json)

Every plugin ships an `oneware-plugin.json` at its root. It lists the assemblies the plugin expects from
OneWare Studio or from other plugins, with the versions it was built against:

```json
{
  "manifestVersion": 1,
  "id": "MyCompany.MyPlugin",
  "dependencies": {
    "OneWare.Essentials": "2027.1.0.0",
    "OneWare.UniversalFpgaProjectSystem": "2027.1.0.0"
  }
}
```

`id` is the package id (`OneWarePluginId`). It is optional, and used to replace the installed plugin when a development
build is loaded with `--modules`.

The `OneWare.Essentials` package generates this file for every project with `EnableDynamicLoading=true`. All
`PackageReference` and `ProjectReference` items marked `Private="false"` are written with their assembly version,
and the file is copied to the build and publish output. Set `OneWareGeneratePluginManifest=false` to write it
yourself. Without the plugin SDK, a project looks like this:

```msbuild
<Project Sdk="Microsoft.NET.Sdk">

    <PropertyGroup>
        <Version>1.0.0</Version>
        <TargetFramework>net11.0</TargetFramework>
        <ImplicitUsings>enable</ImplicitUsings>
        <Nullable>enable</Nullable>
        <EnableDynamicLoading>true</EnableDynamicLoading>
        <AvaloniaUseCompiledBindingsByDefault>true</AvaloniaUseCompiledBindingsByDefault>
        <SelfContained>false</SelfContained>
    </PropertyGroup>

    <ItemGroup>
        <AvaloniaResource Include="Assets\**\*.*" />
    </ItemGroup>
    
    <ItemGroup>
        <PackageReference Include="OneWare.Essentials" Version="2027.1.0" Private="false" ExcludeAssets="runtime;Native" />
        <PackageReference Include="OneWare.UniversalFpgaProjectSystem" Version="2027.1.0" Private="false" ExcludeAssets="runtime;Native" />
    </ItemGroup>
    
</Project>
```

Publish the manifest next to the plugin zip of each release (`{SourceUrl}/{version}/oneware-plugin.json`, or set
`manifestUrl` on the package version), so the package manager can check compatibility before downloading.

### Compatibility rules

`OneWare.Essentials.PackageManager.Compatibility.PluginCompatibilityChecker` checks the manifest before a plugin
is loaded or installed:

- **OneWare assemblies** (`OneWare.*`) and **assemblies of other plugins** need the same major version and an equal
  or newer version. With calendar versioning the major version is the year: a plugin built for `2027.1.0` runs on
  every `2027.x` release, but not on `2028.1`. A plugin built for `2027.3.0` needs at least `2027.3.0`.
  Breaking API changes in OneWare only happen in the first release of a year.
- **Third-party assemblies** (Avalonia, Jint, ONNX Runtime, ...) only need to be present. Their version is not checked.
- A plugin without a valid `oneware-plugin.json` (for example one with the old `compatibility.txt`) is not loaded.

Version numbers only say what *should* work. When the plugin files are on disk, `PluginReferenceVerifier` also looks up
every type, method and field the plugin uses in the assemblies OneWare provides. It only reads metadata and never runs
plugin code:

- **Missing API used by the plugin's own assemblies** (those that reference `OneWare.*`): the plugin is not loaded.
  Without this check it would fail later with a `MissingMethodException` or `TypeLoadException`.
- **Missing API used by a third-party library shipped with the plugin**: reported as a warning only, because the code
  path may never run.

The result is a `CompatibilityReport` (`IPlugin.CompatibilityReport`, null until the plugin was checked). It has typed
`Issues`, a one-line `Summary` and a Markdown version that lists the missing APIs.

The check does not detect a member that was *added* to an OneWare interface your plugin implements. Rebuild against the
newest `OneWare.Essentials` to find those.

### Migrating from compatibility.txt (OneWare Studio 2027.1)

1. Switch the repository to [`OneWare.Plugin.Sdk`](#oneware-plugin-sdk), or target `net11.0` and reference
   `OneWare.Essentials` `2027.1.0` or newer.
2. Remove the custom `GenerateCompatibilityFile` target and any `compatibility.txt` from the project.
3. Publish `oneware-plugin.json` as release asset, and rename `compatibilityUrl` in package manifests to `manifestUrl`.
4. Set `"minStudioVersion": "2027.1.0"` on the new version in the package manifest. Also keep publishing the
   `compatibility.txt` that `PackPlugin` writes: OneWare Studio versions before 1.0.31 ignore `minStudioVersion` and
   treat a missing file as compatible.

### Migrating plugins to OneWare Studio 2027.1

2027.1 is a breaking release. Plugins built for 1.x are not loaded and have to be rebuilt:

- **.NET 11**: target `net11.0`.
- **Manifest**: replace `compatibility.txt` with `oneware-plugin.json` (see above).
- **Avalonia 12**: OneWare uses Avalonia 12, Dock 12 and the OneWare forks `OneWare.AvaloniaEdit` and
  `OneWare.Markdown.Avalonia.*`. Follow the
  [Avalonia 12 breaking changes](https://docs.avaloniaui.net/docs/avalonia12-breaking-changes). The changes plugins
  hit most often:
  - `Watermark` on `TextBox` / `NumericUpDown` is now `PlaceholderText`.
  - `GotFocus` / `LostFocus` handlers take `FocusChangedEventArgs`.
  - Clipboard access is async and the extension methods (`SetTextAsync`, `TryGetTextAsync`) live in
    `Avalonia.Input.Platform`.
  - `Window.SystemDecorations` is now `WindowDecorations`. Custom window templates no longer have `TitleBar`,
    `CaptionButtons` or `ChromeOverlayLayer` parts.
  - `DragDrop.DoDragDropAsync` needs the `PointerPressedEventArgs` that started the drag.
- **ReactiveUI removed**: OneWare no longer references ReactiveUI or ReactiveUI.Avalonia. `System.Reactive` and
  DynamicData are still available:
  - `AvaloniaScheduler.Instance` → `OneWare.Essentials.Helpers.UiScheduler.Instance`
  - ReactiveUI's `DisposeWith` → `OneWare.Essentials.Extensions.DisposableExtensions.DisposeWith`
  - `WhenAnyValue` → DynamicData's `WhenValueChanged` or `INotifyPropertyChanged`
  - Use CommunityToolkit.Mvvm (`ObservableObject`, `RelayCommand`) instead of `ReactiveObject` / `ReactiveCommand`.
- **Status bar**: the status bar has the background of the window instead of the accent color. Extensions for
  `UiExtensionPoints.StatusBarRight` should use `PathIcon`s, white text and images are invisible in the light theme.
- **OpenCvSharp5**: `OpenCvSharp4` is replaced by `OpenCvSharp5` 5.1 with the official runtimes. Update your
  package references. Passing a `null` `Mat` as an optional `InputArray` (for example a mask) now throws, pass
  `default` instead. The native functions of `features2d` and `calib3d` moved to `features` and `geometry`.
- **SkiaSharp 4** (from 2.88). These changes are easy to miss because they only show at runtime:
  - `SKFilterQuality` is gone. For the same result as before use `SKCubicResampler.Mitchell` for `High` when enlarging
    and linear filtering on the nearest mipmap (`SKFilterMode.Linear`, `SKMipmapMode.Nearest`) when reducing the size.
  - Text size and measuring moved from `SKPaint` to `SKFont`.
  - Runtime shaders (SkSL): `sample(child, coord)` is now `child.eval(coord)`, and loops need constant bounds. Test that
    `SKRuntimeEffect.CreateShader` returns no errors for each shader.
- **`(decimal)` casts**: .NET 11 converts `double` to `decimal` exactly, so `(decimal)305.6` has digits like
  `305.60000000000002...`. This is visible in `NumericUpDown`. Convert through the shortest text form instead:
  `decimal.Parse(value.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture)`.
- **Project folders**: `IProjectFolder.GetFolder` returns `null` when the folder does not exist.
- **Text files**: use `OneWare.Essentials.Helpers.TextFile` to change files of the user. It keeps their encoding,
  `File.ReadAllText` / `WriteAllText` do not.
- **Removed obsolete APIs**:

  | Removed | Replacement |
  |---|---|
  | `ISettingsService.RegisterTitled*` | `RegisterSetting` |
  | `ComboBoxSetting` constructor taking `IEnumerable<object>` | constructor taking `object[]` |
  | `AdvancedComboBoxOption.IsEnabledObservable` / `IsVisibleObservable` (had no effect) | modify the options collection of the setting |
  | `ToolCommand.FromShellParams` | `IToolExecutionDispatcherService.CreateToolCommandBuilder` |
  | `ITerminalManagerService.ExecuteInTerminalAsync` without `outputProgress` | overload with `outputProgress` |
  | `IPackageService.RefreshAsync()` | `RefreshAsync(force: false)` |
  | `StorageProviderHelper.SelectSaveFileAsync` short overload | overload with all parameters |
  | `BreakPointMargin` | `BreakPointLineNumberMargin` |
  | `CommandOnEnterBehavior` | `CommandOnKeyPressedBehavior` |
  | `ConstraintFileHelper.Convert` | `ConvertPcfToCcf` |
  | `YosysService.CreateNetListJsonAsync` | `CreateJsonNetListAsync` |
  | `IMainDockService.OpenFiles` as a mutable `Dictionary` | read-only; use `RegisterOpenFile` / `UnregisterOpenFile` |
  | `IPluginService.InstalledPlugins` as a mutable list | `IReadOnlyList<IPlugin>`; use `AddPlugin` / `RemovePlugin` |
  | `IPlugin.CompatibilityReport` as `string` | `CompatibilityReport` object (`Summary`, `Issues`) |
  | `ThemeManager(ISettingsService, IPaths)` | `ThemeManager(ISettingsService)` |
  | Reading `Application.RequestedThemeVariant` | `IThemeService.ActualTheme` (the theme can now be "System") |
  | Legacy cloud DTOs (`UserPlanDto`, `UserBalanceDto`, `CurrentBalance`, ...) | current cloud account API |

- **Tests**: test projects that use `Avalonia.Headless.XUnit` need xUnit v3 (`xunit.v3`) and are executables.

## Plugin packaging and loading

- Plugins are loaded through `IPluginService.AddPlugin(path)`, which copies the plugin folder into a
  session plugin directory, then loads all `*.dll` files in that folder.
- A plugin must include an `oneware-plugin.json` file at its root (see [Plugin manifest](#plugin-manifest-oneware-pluginjson)).
  The check is enforced by `OneWare.Essentials.PackageManager.Compatibility.PluginCompatibilityChecker`.
- GUI modules are discovered by scanning assemblies for `IOneWareModule` implementations.
- CLI modules are discovered by scanning assemblies for `IOneWareCliModule` implementations.
- `IOneWareModule.RegisterServices` contributes services to the desktop app container before
  `Initialize(IServiceProvider)` runs.
- `IOneWareCliModule.RegisterServices` contributes services to the CLI container before
  `RegisterCommands(IServiceProvider)` runs.
- A single assembly may contain both GUI and CLI modules when the feature supports both surfaces.

## Plugins that extend another plugin

A plugin can build on another plugin, for example a camera backend for an AI plugin. Three things make that work:

1. **Package dependency.** Declare the required package per version in the package manifest. The package
   manager installs missing or outdated dependencies first (the UI asks for confirmation and for their
   licenses) and offers to remove dependent packages together with the package they require.

   ```json
   "versions": [
     {
       "version": "1.0.0",
       "dependencies": [ { "id": "OneWare.AI", "minVersion": "1.4.0" } ],
       "targets": [ { "target": "win-x64" } ]
     }
   ]
   ```

2. **Shared assemblies.** Reference the other plugin's contract assembly with `Private="false"` so it is not
   shipped twice. The generated `oneware-plugin.json` lists it like the core assemblies:

   ```json
   "dependencies": {
     "OneWare.Essentials": "2027.1.0.0",
     "OneWare.AI.Extensibility": "1.4.0.0"
   }
   ```

3. **Load order and version check.** At startup, `IPluginService.AddPlugins` loads a plugin after the plugin that
   ships an assembly listed in its `oneware-plugin.json`. The compatibility check accepts assemblies of loaded
   plugins with the same rule as core assemblies (same major version, equal or newer version). When the
   required plugin is missing, the plugin is not loaded and reported as incompatible.

Also declare the other plugin's module ID in `IOneWareModule.Dependencies`, so your module is initialized after it.

## Module lifecycle and dependency injection

`IOneWareModule` is the entry point for desktop/UI plugins:

- `RegisterServices(IServiceCollection services)` lets you register your own services.
- `Initialize(IServiceProvider serviceProvider)` runs after services are registered.
- `Dependencies` allows declaring other module IDs to load before yours.

`IOneWareCliModule` is the entry point for CLI plugins:

- `RegisterServices(IServiceCollection services)` lets you register services needed by CLI commands.
- `RegisterCommands(IServiceProvider serviceProvider)` returns the commands your module contributes.
- `Dependencies` allows declaring other CLI module IDs that must load first.
- CLI module types must be public, non-abstract, and expose a parameterless constructor so the CLI loader can discover and instantiate them.
- Top-level command names must be plain words (letters, digits, `-`, `_`). The Studio executable only switches to
  CLI mode when the first argument looks like a command name, so names containing `.`, `/` or `:` would be treated
  as a file to open in the GUI.

CLI modules are intentionally headless: they should not depend on Avalonia UI state, windows, or
desktop-only lifecycles. Prefer shared services for reusable logic and keep CLI-specific behavior in
the command layer.

To update a running Studio from a CLI command, register a handler in your GUI module and send the command from
the CLI module. Handlers run on the UI thread; prefix command names with your plugin id to avoid collisions.

```csharp
// GUI module (Initialize)
serviceProvider.Resolve<IIpcCommandService>()
    .RegisterCommand("myplugin-reload", argument => ReloadAsync(argument));

// CLI command
var channel = StudioInstanceChannel.Default;
if (channel.IsStudioRunning())
    await channel.SendCommandAsync("myplugin-reload", "some-argument", cancellationToken);
```

Use `serviceProvider.Resolve<T>()` or `ContainerLocator.Current` to resolve OneWare services.

## Styling

Plugins share the host's design system (tokens and style classes like `primary`, `card`, `badge`, `h3`, `muted`).
Use the classes instead of inline colors, borders or font sizes. For monochrome icons use
`<PathIcon Data="{DynamicResource Icon.Name}" />`, which follows the surrounding foreground color.
See [Styling.md](./Styling.md).

## OneWare.Essentials interfaces

Below is a concise guide to the public interfaces in `OneWare.Essentials`. Use them as stable
integration points.

### Models

- `IPlugin` (src/OneWare.Essentials/Models/IPlugin.cs): plugin descriptor with `Id`, `Path`,
  and compatibility status.
- `IApplicationCommand` (src/OneWare.Essentials/Models/IApplicationCommand.cs): defines a named
  command that can bind to key gestures and execute against an Avalonia `ILogical` source.
- `IProjectExplorerNode` (src/OneWare.Essentials/Models/IProjectExplorerNode.cs): base UI node for
  the project explorer tree (header, icon, children, visual state).
- `IProjectEntry` (src/OneWare.Essentials/Models/IProjectEntry.cs): common file/folder entry data,
  including `Root`, `TopFolder`, `RelativePath`, and `FullPath`.
- `IProjectFile` / `IProjectFolder` (src/OneWare.Essentials/Models/IProjectFile.cs,
  src/OneWare.Essentials/Models/IProjectFolder.cs): file or folder entry operations
  like `AddFile`, `GetEntry`, `GetFiles`, and `GetDirectories`. `GetFiles` skips hidden files (names starting with a
  dot, or files hidden by the operating system) unless `includeHidden` is set. `RefreshAsync` updates a folder
  after files changed on disk.
- `IProjectRoot` (src/OneWare.Essentials/Models/IProjectRoot.cs): root folder for a project,
  tracks `ProjectTypeId`, `ProjectPath`, and include/exclude logic. Override `IsDirectoryExcluded` to skip whole
  folders without reading them. `ShowHiddenFiles` is the state of the button in the project explorer.
- `IProjectRootWithFile` (src/OneWare.Essentials/Models/IProjectRootWithFile.cs): adds a project
  file path, `UniversalProjectProperties`, and modification tracking.
- `IPackageState` (src/OneWare.Essentials/Models/IPackageState.cs): package status for the package
  manager UI, including progress and installed version data.

### Services

The following sections document the core services and their key functions.

#### `IOneWareModule` (src/OneWare.Essentials/Services/IOneWareModule.cs)

- `Id`: module identifier (defaults to class name in `OneWareModuleBase`).
- `Dependencies`: other module IDs that must load before this one.
- `RegisterServices(IServiceCollection)`: add services to the DI container.
- `Initialize(IServiceProvider)`: run after services are registered.

#### `IOneWareCliModule` (src/OneWare.Essentials/Services/IOneWareCliModule.cs)

- `Id`: module identifier (defaults to class name in `OneWareCliModuleBase`).
- `Dependencies`: other CLI module IDs that must load before this one.
- `RegisterServices(IServiceCollection)`: add services to the CLI DI container.
- `RegisterCommands(IServiceProvider)`: return top-level CLI commands for registration.
- Module type: must be public, non-abstract, and expose a parameterless constructor for CLI discovery.

#### `IIpcCommandService` (src/OneWare.Essentials/Services/IIpcCommandService.cs)

- `RegisterCommand(name, handler)`: handles a command sent to the running Studio (UI thread, optional string argument).
- `ExecuteAsync(name, argument)`: runs a registered handler; returns false for unknown commands.
- Send commands with `StudioInstanceChannel.Default.SendCommandAsync` (`src/OneWare.Essentials/Helpers/StudioInstanceChannel.cs`),
  which also offers `IsStudioRunning()` and `WaitForExitAsync()`.

#### `IPluginService` (src/OneWare.Essentials/Services/IPluginService.cs)

- `InstalledPlugins`: read-only list of the current plugins, including those that were not loaded.
- `AddPlugin(string path)`: loads a plugin folder and registers any modules.
- `RemovePlugin(IPlugin plugin)`: removes a plugin from the session.

#### `IPaths` (src/OneWare.Essentials/Services/IPaths.cs)

Provides all app path locations: `AppDataDirectory`, `ProjectsDirectory`, `PackagesDirectory`,
`PluginsDirectory`, `SettingsPath`, `TempDirectory`, and more. Use these instead of hard-coded paths.

#### `IWindowService` (src/OneWare.Essentials/Services/IWindowService.cs)

- `RegisterUiExtension(string key, OneWareUiExtension)`: add UI by key. Use the constants in `UiExtensionPoints`.
- `GetUiExtensions(string key)`: retrieve registered UI extensions.
- `RegisterMenuItem(string key, params MenuItemModel[])`: inject menu items by path. Use the constants in `MenuPaths`.
- `GetMenuItems(string key)`: read menu entries for a path.
- `Show(...)`, `ShowDialogAsync(...)`: open windows/dialogs.
- `ShowMessageBoxAsync`, `ShowMessageAsync`, `ShowYesNoAsync`, `ShowYesNoCancelAsync`,
  `ShowProceedWarningAsync`, `ShowInputAsync`, `ShowFolderSelectAsync`, `ShowInputSelectAsync`:
  common dialogs and prompts.
- `ShowNotification(...)`, `ShowNotificationWithButton(...)`: toast notifications.
- `ActivateMainWindow()`: bring the main window to foreground.

#### `IThemeService` (src/OneWare.Essentials/Services/IThemeService.cs)

- `ActualTheme`: the theme that is shown, always `Dark` or `Light`, even when the user selected "System".
- `ActualThemeChanges`: emits the current theme on subscription and on every change (UI thread).

#### `IMainDockService` (src/OneWare.Essentials/Services/IMainDockService.cs)

- `RegisterDocumentView<T>(extensions)`: map file extensions to document view models.
- `RegisterFileOpenOverwrite(action, extensions)`: override open behavior for extensions.
- `RegisterLayoutExtension<T>(location)`: add dockable layout extensions.
- `Show<T>()` / `Show(IDockable)`: display dockable views.
- `OpenFileAsync(fullPath)` / `CloseFileAsync(fullPath)`: open/close documents.
- `OpenFiles`: read-only view of the open documents by path key. `RegisterOpenFile(fullPath, document)` and
  `UnregisterOpenFile(fullPath)` change it; most plugins only need `OpenFileAsync` / `CloseFileAsync`.
- `LoadLayout(name, reset)` / `SaveLayout()`: manage layout persistence.
- `SearchView(...)`: find a dockable in the layout.
- `InitializeContent()`: initialize dock content when needed.

#### `IProjectExplorerService` (src/OneWare.Essentials/Services/IProjectExplorerService.cs)

- `AddProject`, `TryCloseProjectAsync`, `ReloadProjectAsync`, `SaveProjectAsync`: project lifecycle.
- `LoadProjectFolderDialogAsync`, `LoadProjectFileDialogAsync`, `LoadProjectAsync`: load projects.
- `GetRootFromFile(filePath)`: map a file to its project root.
- `GetEntryFromFullPath(path)`: resolve or construct nodes for UI navigation.
- `RegisterConstructContextMenu(...)`: extend project explorer context menus.
- `ImportAsync(...)`: import files/folders into a project.
- `LoadRecentProjects()`, `OpenLastProjectsFileAsync()`: recent project helpers.
- Selection helpers: `ClearSelection`, `AddToSelection`.

#### `IProjectManagerService` (src/OneWare.Essentials/Services/IProjectManagerService.cs)

- `RegisterProjectManager(id, manager)`: register a project type.
- `GetManager(id)` / `GetManagerByExtension(extension)`: resolve project manager by ID/extension.

#### `IProjectActionService` (src/OneWare.Essentials/ProjectActions/IProjectActionService.cs)

Project-type independent Build / Clean / Run / Program / Debug actions. The shared toolbar, the **Build** menu
(`Ctrl+Shift+B` build, `F5` debug, `Ctrl+F5` run) and the debugger panel all run through it.

- `RegisterProvider<T>()` / `RegisterProvider(provider)`: add an `IProjectActionProvider` for your project type.
  A provider implements `Supports(project, kind)` (cheap, called for UI state) and
  `ExecuteAsync(ProjectActionRequest)` (honour `request.CancellationToken`).
- `Priority`: the highest-priority supporting provider wins; generic fallbacks use negative values
  (the debugger registers a `-100` Debug fallback for projects with a target preparer or a declared
  `Debugger/Executable`).
- `UsesSharedToolBar`: return `false` if your project type has its own toolbar (FPGA projects do); the actions
  remain available through the Build menu and `ExecuteAsync`.
- `ExecuteAsync(kind, project?)`: runs on the active project by default. Build, Run and Debug save open files
  first. Only one top-level action runs at a time; calls made from inside a provider (e.g. Debug triggering
  Build) run as part of the outer action.
- Return `BuildArtifact`s from Build; `GetArtifacts(project)` exposes them, and the debugger uses the
  first `Executable`/`Elf` artifact instead of searching the project folder.

C/C++ software projects (`.swproj`, module `src/OneWare.SoftwareProjectSystem`, desktop only) are the reference
provider. The project file stores `buildSystem` (`simple` calls the compiler directly with incremental,
parallel builds; `cmake` uses the project's `CMakeLists.txt`), `kit`, `configuration` (`Debug`/`Release`), `output`,
`cStandard`/`cxxStandard`, `includeDirectories`, `defines`, `compilerFlags`, `linkerFlags`, `libraries`,
`cmakeArguments` and `runArguments`, plus the usual `include`/`exclude` file patterns and `compileExcluded` (files the
simple build skips; toggled with "Exclude from build" in the explorer). Output goes to `build/<configuration>`, and `build/compile_commands.json`
is written for clangd. Toolchain kits (host GCC/Clang and cross GCCs such as `arm-none-eabi` found on `PATH`)
come from `ToolchainKitService` in that module (`RegisterKit` adds more; it isn't part of the plugin API yet).
Compiler errors appear in the error list under the source `C/C++ Build`.
Chat agents get `cpp_list_options`, `cpp_create_project`, `cpp_open_project` and `cpp_get_project_overview` from this
module, and `folder_open_project` / `folder_create_project` from `OneWare.FolderProjectSystem`. New projects are
created through `SoftwareProjectFactory`, which the creator dialog uses too.

#### `IProjectSettingsService` (src/OneWare.Essentials/Services/IProjectSettingsService.cs)

- `AddProjectSetting`, `AddProjectSettingIfNotExists`: register project-specific settings.
- `GetProjectSettingsList(...)`, `GetProjectCategories()`: enumerate settings.
- `GetDefaultProjectCategory()`: default category name.

#### `ISettingsService` (src/OneWare.Essentials/Services/ISettingsService.cs)

- `RegisterSettingCategory`, `RegisterSettingSubCategory`: group settings.
- `Register<T>(key, defaultValue)`: register a plain setting.
- `RegisterSetting(...)`, `RegisterCustom(...)`: register richer settings.
- `GetSetting`, `HasSetting`, `GetSettingValue<T>`, `SetSettingValue(...)`: access values.
- `Bind<T>(key, observable)`, `GetSettingObservable<T>(key)`: reactive settings.
- `Load(path)`, `Save(path, autoSave)`, `Reset(key)`, `ResetAll()`: storage and reset.

#### `IApplicationCommandService` (src/OneWare.Essentials/Services/IApplicationCommandService.cs)

- `RegisterCommand(IApplicationCommand)`: add an application command.
- `LoadKeyConfiguration()`, `SaveKeyConfiguration()`: key binding persistence.
- `TextAreaApplicationCommand` (src/OneWare.Essentials/Commands/TextAreaApplicationCommand.cs):
  wraps an AvaloniaEdit `RoutedCommand` so it runs on the focused editor (or the active document
  when run from the command palette). The built-in editor shortcuts (undo, copy, find, delete
  line, ...) are registered this way as `Editor: ...` commands, so users can rebind them. Pass
  `takeOverGesture: true` to move the AvaloniaEdit default gesture to the application command.

#### `ILanguageManager` (src/OneWare.Essentials/Services/ILanguageManager.cs)

- `RegisterTextMateLanguage(id, grammarPath, extensions)`: syntax highlighting.
- `RegisterLanguageExtensionLink(source, target)`: map extension to another language.
- `RegisterService(type, workspaceDependent, supportedFileTypes)`: LSP service registration.
- `RegisterStandaloneTypeAssistance(type, supportedFileTypes)`: editor assistance only.
- `GetLanguageService(fullPath)`, `GetTypeAssistance(IEditor)`: resolve per-file services.

#### `IEditorHoverService` (src/OneWare.Essentials/Services/IEditorHoverService.cs)

- `RegisterProvider(IEditorHoverProvider)`: editors ask providers in registration order before the language
  server hover. A provider gets an `EditorHoverRequest` (editor, offset, word) and returns a control or view
  model for the popup, or `null` to pass. The debugger uses it to show variable values while a session is halted.

#### `IErrorService` (src/OneWare.Essentials/Services/IErrorService.cs)

- `RegisterErrorSource(source)`: add a diagnostic source.
- `RefreshErrors(errors, source, filePath)`: replace diagnostics for a file.
- `Clear(source)`, `ClearFile(filePath)`: remove diagnostics.
- `GetErrors()`, `GetErrorsForFile(filePath)`: enumerate diagnostics.
- `ErrorRefresh` event: notify listeners to update.

#### `IOutputService` (src/OneWare.Essentials/Services/IOutputService.cs)

- `WriteLine(text, color, owner)`: append line with optional color/project owner.
- `Write(text, color, owner)`: append inline text.

#### `IFileIconService` (src/OneWare.Essentials/Services/IFileIconService.cs)

- `RegisterFileIcon(IObservable<IImage>, extensions)` / `RegisterFileIcon(resourceName, extensions)`.
- `GetFileIcon(extension)`: resolve `IImage` observable.
- `GetFileIconModel(extension)`: resolve `IconModel`.

#### `IChildProcessService` (src/OneWare.Essentials/Services/IChildProcessService.cs)

- `StartChildProcess(startInfo)`, `GetChildProcesses(path)`, `Kill(...)`: process control.
- `ExecuteShellAsync(path, arguments, workingDirectory, status, ...)`: run a tool with UI status.
- `StartWeakProcess(path, arguments, workingDirectory)`: launch and track a weak process.

#### `ITerminalManagerService` (src/OneWare.Essentials/Services/ITerminalManagerService.cs)

- `ExecuteInTerminalAsync(command, id, workingDirectory, showInUi, timeout, outputProgress, cancellationToken)`:
  run a command in a terminal pane and return the result. Pass an optional `IProgress<string>`
  as `outputProgress` to receive the accumulated output in real time while the command runs
  (rate limited to a few updates per second).
  Completion is detected through the shell integration markers the shell emits at prompt
  boundaries. Always pass a `timeout`: shells without working integration fall back to
  treating a command as finished once its output has been idle for a few seconds, and the
  `timeout` is the only hard upper bound. `TerminalExecutionResult.TimedOut` is `true` when
  the command was aborted (timeout or cancellation); in that case the terminal is interrupted
  with Ctrl+C and, if that fails, its process tree is killed.
  Calls with the same `id` share a persistent shell (concurrent calls get extra tabs), so the
  working directory and environment carry over. A `workingDirectory` moves the shell there and
  the move persists; without one the command runs where the previous one ended.
  `TerminalExecutionResult.WorkingDirectory` reports the shell's directory afterwards (null
  without shell integration). The overload with a `title` parameter sets the tab title
  separately from the pool `id`, e.g. one pool per chat session titled "AI Chat".

#### `IToolService` (src/OneWare.Essentials/Services/IToolService.cs)

- `Register(toolContext)`: add a tool. At least one strategy must become available for it
  separately (see below), before or after this call, in any order.
- `RegisterStrategy(strategy)`: register a strategy globally, under its own `GetStrategyKey()`.
  Only available to a tool that lists this key in its own `ToolContext.PreferredStrategyKeys`
  (tool-side opt-in).
- `RegisterStrategy(strategy, supportedToolKeys)` / `RegisterStrategy(strategy, supportsTool)`:
  same, plus a strategy-side opt-in - available to exactly the given tool keys, or to any tool
  matching the predicate, regardless of whether those tools listed it as preferred. Use the
  predicate form when the supported tools can't be enumerated up front (e.g. a Docker extension
  matching tools by name pattern); it's re-evaluated on demand, so it also covers tools registered
  after the strategy, since plugin load order isn't guaranteed.
- `RegisterUniversalStrategy(strategy)`: register a strategy available to every tool - used for a
  generic fallback like a native-process strategy, which needs no tool-specific wiring.
- `Unregister(toolContext)` / `Unregister(toolKey)` / `UnregisterStrategy(strategyKey)`: remove.
- `GetAllTools()`, `GetStrategies(toolKey)`, `GetStrategy(toolKey)`, `GetStrategyKeys(toolKey)`,
  `TryGetStrategy(toolKey, strategyKey)`: query registered tools and strategies. `TryGetStrategy`
  bypasses the tool's configured setting - used to resolve a `ToolCommand.ForcedStrategyKey`.
- `GetStrategyConfiguration(toolKey[, prefix])`, `SetStrategyConfigurationValue(toolKey, key, value)`,
  `GetEffectiveStrategyConfiguration(command)`: read/write opaque per-tool strategy configuration
  (e.g. `"docker.image"`), layered as plugin default -> user Settings override -> per-call override
  (`ToolCommand.StrategyConfigurationOverrides` / `IToolCommandBuilder.WithStrategyConfiguration`). A
  strategy implementation should read via `GetEffectiveStrategyConfiguration` rather than merging the
  layers itself.

#### `IToolExecutionStrategy` (src/OneWare.Essentials/Services/IToolExecutionStrategy.cs)

- `ExecuteAsync(ToolCommand)`: run a tool and wait for completion.
- `StartWeakProcess(ToolCommand)`: start a fire-and-forget process without tracking it.
- `StartProcess(ToolCommand)` / `StopProcess(handle)`: start a long-running background process
  tracked by an opaque `Guid` handle, and stop it later.
- `GetStrategyName()`: display name.
- `GetStrategyKey()`: unique key, used for registration and `ToolCommand.ForcedStrategyKey`.

#### `IToolExecutionDispatcherService` (src/OneWare.Essentials/Services/IToolExecutionDispatcherService.cs)

- `ExecuteAsync(ToolCommand)` / `StartWeakProcess(ToolCommand)` / `StartProcess(ToolCommand)` /
  `StopProcess(handle)`: dispatch a tool command through its configured execution strategy (or the
  strategy named by `ToolCommand.ForcedStrategyKey`, if set). `StopProcess` routes back to whichever
  strategy started the process, even if the tool's configured strategy has since changed.
- `CreateToolCommandBuilder(toolName)`: entry point for the fluent `IToolCommandBuilder` used to
  build a `ToolCommand`.

#### `IPackageService` (src/OneWare.Essentials/Services/IPackageService.cs)

- `RegisterPackage(Package)` / `RegisterPackageRepository(url)`: add packages/repositories.
- `RefreshAsync()`: refresh package metadata.
- `InstallAsync(...)`, `UpdateAsync(...)`, `RemoveAsync(packageId)`: package lifecycle.
- `CheckCompatibilityAsync(packageId, version)`: compatibility check.
- `DownloadLicenseAsync(package)`, `DownloadPackageIconAsync(package)`: metadata downloads.
- `PackagesUpdated`, `PackageProgress` events: UI refresh and progress.

#### `IPackageWindowService` (src/OneWare.Essentials/Services/IPackageWindowService.cs)

- `ShowExtensionManager(...)`, `ShowExtensionManagerAsync(packageId)`: show extension manager UI.
- `ShowExtensionManagerAndTryInstallAsync(packageId)`, `QuickInstallPackageAsync(packageId)`:
  open the UI and optionally install.

#### `IApplicationStateService` (src/OneWare.Essentials/Services/IApplicationStateService.cs)

- `AddState(status, state, terminate)`: add a running state/process.
- `RemoveState(process, finishMessage)`: mark a state as completed.
- `RegisterAutoLaunchAction`, `RegisterPathLaunchAction`, `RegisterUrlLaunchAction`:
  add custom launch handlers.
- `ExecuteAutoLaunchActions`, `ExecutePathLaunchActions`, `ExecuteUrlLaunchActions`:
  invoke handlers for a launch request.
- `RegisterShutdownAction`, `RegisterShutdownTask`: lifecycle hooks.
- `TryShutdownAsync()`, `TryRestartAsync()`: app lifecycle operations.
- Notification helpers: `AddNotification`, `ClearNotifications`.

#### `IEnvironmentService` (src/OneWare.Essentials/Services/IEnvironmentService.cs)

- `SetEnvironmentVariable(key, value)`: set environment variables for tool execution.
- `SetPath(key, path)`: modify PATH entries.

#### `IHttpService` (src/OneWare.Essentials/Services/IHttpService.cs)

- `DownloadFileAsync(url, stream/location, progress, timeout, cancellationToken)`.
- `DownloadAndExtractArchiveAsync(url, location, progress, timeout, cancellationToken)`.
- `DownloadImageAsync(url, timeout, cancellationToken)`, `DownloadTextAsync(url, timeout, cancellationToken)`.

#### `ISecretStore` (src/OneWare.Essentials/Services/ISecretStore.cs)

- `Get(service, account)`, `Set(service, account, secret)`, `Remove(service, account)`: secrets in the OS
  credential store (Keychain, Secret Service, Windows: DPAPI-encrypted files in the app data folder).
- Calls may block (unlock prompts, D-Bus), so call them off the UI thread. Pick a `service` name unique to
  your plugin. The OneWare Cloud login and the Copilot connectors use it.

#### `IChatService` (src/OneWare.Essentials/Services/IChatService.cs)

- `InitializeAsync()`: setup and authenticate.
- `SendAsync(prompt)`: send a prompt.
- `PrepareMessage(text, replaceExisting = false)`: write text into the chat input without sending it, so the user can
  review and send it. By default it is added below text already typed; `replaceExisting: true` replaces that text. On
  the registered service it goes to the shown chat of that service or a new one. Returns `false` if the service does
  not support it. It does not open the chat panel and is ignored while the panel is not loaded; call
  `IMainDockService.Show(IChatManagerService, ...)` first.
- `AbortAsync()`: cancel current request.
- `NewChatAsync()`: reset conversation state.
- Events: `SessionReset`, `EventReceived`, `StatusChanged` for UI updates.
- `IChatServiceWithSessions`: resumable sessions (`CurrentSessionId`, `LoadSessionAsync`) for the chat history.
- `IChatServiceWithParallelSessions`: `CreateSession()` returns another instance of the service with its own
  session, model selection and events. The chat panel uses it whenever another chat of the service is still loaded
  (e.g. working in the background), so several conversations can run at the same time; it disposes the instance
  when the chat is unloaded. Services without it run one chat at a time.
- `IChatServiceWithMentions`: what the user can mention in a prompt with `@`.
- `IChatServiceWithCommands`: commands offered while the user types a prompt that starts with `/`. They are sent like
  any other prompt, so the service recognizes and runs them in `SendAsync`.

#### `IChatManagerService` (src/OneWare.Essentials/Services/IChatManagerService.cs)

- `RegisterChatService(IChatService)`: add a chat provider.
- `SelectedChatService`: provider of the shown chat. Setting it opens a new chat with that provider (a working
  chat keeps running in the background).
- `SaveState()`: persist the loaded chats and which chat was shown last.

#### `IChatAgentService` (src/OneWare.Essentials/Services/IChatAgentService.cs)

- `Agents` / `SelectedAgent`: the agents offered in the chat agent picker and the selected one.
- `RegisterAgent(ChatAgentDefinition)`: add a selectable agent (see "Chat agents").
- `Refresh()`: re-read the markdown agents of the active project.

#### `IAiFunctionProvider` (src/OneWare.Essentials/Services/IAiFunctionProvider.cs)

- `RegisterFunction(IOneWareAiFunction)`: register an AI tool. Tools registered while chats are open are
  pushed to their live sessions too.
- `RegisterAgent(OneWareAiAgent)`: register a custom agent (see "AI agents and skills").
- `RegisterSkill(OneWareAiSkill)`: register an on-demand skill document.
- `RegisterSkillDirectory(string)`: register a directory of skills shipped with the plugin.
- `GetTools()`: return the registered tools for chat or automation.
- `ToolsChanged` event: raised when the result of `GetTools()` changes.
- `FunctionStarted`, `FunctionProgress`, `FunctionCompleted` events identify each concurrent
  invocation by its unique ID.
- Set `OneWareAiFunction.IsReadOnly` on tools that only read state, so read-only chat agents
  (`Plan`, `Ask`) may use them. Everything else is blocked for those agents.
- Set `OneWareAiFunction.InvocationHandler` when a tool needs an
  `AiFunctionInvocationContext` for invocation-scoped progress reporting. Keep `Handler` as the
  typed delegate used to generate the tool schema.
- Set `OneWareAiFunction.AlwaysLoaded` only on tools the model needs in almost every turn. When a chat has
  many tools, the others are deferred behind the runtime's tool search and found by name and description.

#### `ISerialMonitorService` (src/OneWare.Essentials/Services/ISerialMonitorService.cs)

Dockable serial monitor placeholder; no additional API surface today.

#### `IWelcomeScreenService` / `IWelcomeScreenItem`

- `RegisterItemToNew`, `RegisterItemToOpen`, `RegisterItemToWalkthrough`: add welcome screen items.
- `IWelcomeScreenItem` provides `Name`, `Icon`, `Command` and `Priority` (lower comes first, default `0`; equal
  priorities keep registration order) for UI rendering. Built-in project types use `3`+ so plugin items with the
  default priority appear first.

#### `ICompositeServiceProvider` (src/OneWare.Essentials/Services/ICompositeServiceProvider.cs)

Aggregates services from the app and plugins via `IServiceProvider` and `IServiceProviderIsService`.

### Services in practice

Common extension patterns used across the built-in modules:

- Add project explorer menu items using `IProjectExplorerService.RegisterConstructContextMenu`.
- Add main menu items using `IWindowService.RegisterMenuItem` with a path from `MenuPaths`, such as `MenuPaths.FileNew`.
- Show tools or documents using `IMainDockService.Show<T>()` and `IMainDockService.OpenFileAsync`.
- Register settings for your module via `ISettingsService.RegisterSetting`.
- Attach file icons with `IFileIconService.RegisterFileIcon`. Prefer the built-in `FileIcon.*` resources (see `docs/Styling.md`).
- Emit build or tool output via `IOutputService.WriteLine` and report errors via `IErrorService`.


### View models and editor integration

- `IExtendedDocument` (src/OneWare.Essentials/ViewModels/IExtendedDocument.cs): dockable documents
  with save/close lifecycle and diagnostic navigation.
- `IExtendedTool` (src/OneWare.Essentials/ViewModels/IExtendedTool.cs): dockable tools with an icon.
- `IEditor` (src/OneWare.Essentials/ViewModels/IEditor.cs): editor documents with access to
  `ExtendedTextEditor` and `TextDocument`.
- `IStreamableDocument` (src/OneWare.Essentials/ViewModels/IStreamableDocument.cs): enable live
  streaming to a document view.
- `IWaitForContent` (src/OneWare.Essentials/ViewModels/IWaitForContent.cs): lazy initialize content.
- `ICanHaveObservableItems` (src/OneWare.Essentials/ViewModels/ICanHaveObservableItems.cs):
  observable item collections.
- `INoSerializeLayout` (src/OneWare.Essentials/ViewModels/INoSerializeLayout.cs): opt out of layout
  persistence.

### Language and editor services

- `ILanguageService` (src/OneWare.Essentials/LanguageService/ILanguageService.cs): LSP-backed
  language service operations (completion, hover, formatting, etc.).
- `ITypeAssistance` (src/OneWare.Essentials/LanguageService/ITypeAssistance.cs): editor assistance
  for comments, formatting, and UI quick options.
- `IFoldingStrategy` / `IFormattingStrategy`
  (src/OneWare.Essentials/EditorExtensions/IFoldingStrategy.cs,
  src/OneWare.Essentials/EditorExtensions/IFormattingStrategy.cs): custom folding and formatting
  handlers.

## Universal FPGA Project System

The Universal FPGA Project System provides the project model, toolchain integration, and hardware
model for FPGA workflows. It is designed to be extended by plugins.

### Project model and files

- Project file extension: `.fpgaproj` (see `UniversalFpgaProjectRoot.ProjectFileExtension`).
- Project type ID: `UniversalFPGAProject` (see `UniversalFpgaProjectRoot.ProjectType`).
- Project files use JSON via `UniversalProjectProperties`. Keys are case-insensitive and stored in
  the project file. Common keys:
  - `include` / `exclude`: arrays of glob-like patterns used by `IsPathIncluded`.
  - `topEntity`: name of the top-level entity or module. The file that contains it is resolved by scanning the project's HDL files (see `FpgaService.GetAllTopEntitiesAsync`). It can be set from the project settings or via the **Set Top Entity** context menu entry on an HDL file in the project explorer. Old files that stored a file path in `topEntity` are migrated automatically on load. Use `IsTopEntityFile(IProjectFile)` / `IsTopEntityFile(string relativePath)` to check whether a file contains the current top entity.
  - `toolchain`: toolchain ID to run on compile.
  - `loader`: loader ID to use for programming.
  - `board`: selected hardware board (evaluation board) name. The legacy key `fpga` is automatically migrated to `board` on load.
  - `testBenches`: list of relative paths flagged as test benches.
  - `compileExcluded`: list of relative paths excluded from compile.

`UniversalFpgaProjectRoot` also registers project entry modification handlers to update:
- Test bench overlays.
- Top entity overlays (marks the file that contains the current `topEntity`).
- Reduced opacity for compile-excluded files.

Project-specific files:
- `device-settings/<fpga>.deviceconf` stores board-specific settings
  (`FpgaSettingsParser` reads/writes a string map).
- `<testbench>.tbconf` stores test bench context (e.g. selected simulator).

### FpgaService registry

`FpgaService` is the central registry for FPGA extension points:

- `RegisterFpgaPackage(IFpgaPackage)` for hardware packages.
- `RegisterFpgaExtensionPackage(IFpgaExtensionPackage)` for board extensions.
- `RegisterToolchain<T>()`, `RegisterLoader<T>()`, `RegisterSimulator<T>()`.
- `RegisterTemplate<T>()` for project templates.
- `RegisterPreCompileStep<T>()` for pre-compile hooks.
- `RegisterNodeProvider<T>()` for HDL node extraction.
- `RegisterProjectPropertyMigration(...)` for project property migrations.
- `RegisterProjectEntryModification(Action<IProjectEntry>)` for custom project explorer adornments. To mark a file
  (e.g. top entity, testbench), prefer `entry.AddTag(key, new ProjectExplorerTag("Top", ProjectExplorerTagKind.Accent))`
  / `entry.RemoveTag(key)`, which shows a pill after the name, over icon overlays.

### Hardware packages

Hardware is loaded from `IPaths.PackagesDirectory/Hardware` with this structure:

```
Hardware/
  <PackageName>/
    FPGA/
      <FpgaName>/
        fpga.json
        gui.json (optional)
    Extensions/
      <ConnectorName>/
        <ExtensionName>/
          extension.json
          gui.json (optional)
```

You can also point to embedded assets using `avares://` URIs.

JSON structure for `fpga.json` (see `FpgaBase`):

```json
{
  "pins": [{ "name": "P1", "description": "CLK" }],
  "interfaces": [
    {
      "name": "UART",
      "connector": "PMOD",
      "pins": [{ "name": "TX", "pin": "P1" }]
    }
  ],
  "properties": { "VendorToolchain_Device": "XC7A35T" }
}
```

JSON structure for `extension.json` (see `FpgaExtensionBase`):

```json
{
  "pins": [{ "name": "J1", "description": "GPIO", "interfacePin": "TX" }],
  "interfaces": [
    {
      "name": "PMOD_OUT",
      "connector": "PMOD",
      "pins": [{ "name": "TX", "pin": "J1" }]
    }
  ]
}
```

### Toolchains, loaders, simulators, templates, nodes

Implement these interfaces to extend the toolchain pipeline:

- `IFpgaToolchain` (src/OneWare.UniversalFpgaProjectSystem/Services/IFpgaToolchain.cs):
  called by `FpgaService.RunToolchainAsync`. Typical responsibilities:
  - `OnProjectCreated`: set default project properties.
  - `LoadConnections` / `SaveConnections`: translate pin assignments to a toolchain format
    (example: `YosysToolchain` uses a PCF file).
  - `CompileAsync`: run synthesis/fit/assemble or orchestration.
- `IFpgaLoader` (src/OneWare.UniversalFpgaProjectSystem/Services/IFpgaLoader.cs):
  handles programming/download (example: `OpenFpgaLoader`).
- `IFpgaSimulator` (src/OneWare.UniversalFpgaProjectSystem/Services/IFpgaSimulator.cs):
  runs test benches and can provide UI with `TestBenchToolbarTopUiExtension`.
- `IFpgaProjectTemplate` (src/OneWare.UniversalFpgaProjectSystem/Services/IFpgaProjectTemplate.cs):
  fills a new project with starter files.
- `IFpgaPreCompileStep` (src/OneWare.UniversalFpgaProjectSystem/Services/IFpgaPreCompileStep.cs):
  optional steps executed before compile.
- `INodeProvider` (src/OneWare.UniversalFpgaProjectSystem/Services/INodeProvider.cs):
  extracts HDL nodes from an `IProjectFile`. The pin planner uses this to build
  connectable nodes for the top entity.

### Pin planner and connections

- The pin planner loads the selected FPGA (`IFpgaPackage.LoadFpga`) and runs the node provider on
  the top entity to build `FpgaNode` instances.
- Toolchains can persist connections in their own formats and must implement
  `LoadConnections` / `SaveConnections`.
- The selected FPGA name is stored in the project property `fpga`.

### UI extension hooks used by Universal FPGA tooling

Use `IWindowService.RegisterUiExtension` with the constants of `UiExtensionPoints` (`OneWare.Essentials.Services`) and
`FpgaUiExtensionPoints` (`OneWare.UniversalFpgaProjectSystem.Services`):

- `UiExtensionPoints.MainToolBar`, `MainToolBarLeft`, `MainToolBarRight`: main toolbar, shown in both window layouts.
- `UiExtensionPoints.ProjectSelector`: project selection at the start of the toolbar, shown in both window layouts.
- `UiExtensionPoints.CompactToolBar`: next to the project selection, only shown in the compact window layout (used for
  the branch).
- `UiExtensionPoints.StatusBarRight`: right side of the status bar.
- `FpgaUiExtensionPoints.CompileMenu`: compile button menu.
- `FpgaUiExtensionPoints.PinPlannerMenu`: pin planner menu.
- `FpgaUiExtensionPoints.DownloaderConfiguration`: download configuration area.
- `FpgaUiExtensionPoints.PinPlannerWindowTopRight`: pin planner window (top right region).
- `UiExtensionPoints.EditorBottom`: below the text editor.
- `UiExtensionPoints.WelcomeHeader`: welcome screen, below the app logo and version. Meant for short, subtle hints
  (one `caption` line with `link` buttons); hide the control when it no longer applies, so it leaves no gap.
- `UiExtensionPoints.EditorTop`: top editor panel (used for test bench toolbar). Use the `Border.editor-bar` /
  `WrapPanel.editor-bar-items` style classes so the bar matches the others and wraps on small screens
  (see `docs/Styling.md`, "Editor bar").

## Suggested validation and troubleshooting

- Ensure `oneware-plugin.json` matches the core dependency versions (same major version, not newer than the
  running OneWare Studio).
- To test a local build without installing it, start Studio with `--modules <folder>` (several folders are separated by
  `;`). `dotnet run` in a repository with `OneWare.Plugin.Sdk` does this for you.
- Verify your module class is public and implements `IOneWareModule` and/or `IOneWareCliModule`.
- If CLI commands do not appear under `oneware --help`, verify the assembly is copied with the
  plugin and the command name does not collide with an existing top-level command or alias.
- If your UI does not appear, confirm you used the correct UI extension key.
- For FPGA tooling, confirm your toolchain ID matches the project `toolchain` property.

## Chatbot integration

To add your own chat service (for example, a Copilot-like integration), implement
`IChatService` and register it with `IChatManagerService`.

Key points:

- `IChatService.InitializeAsync` should set up any connections, models, or auth.
- Use `EventReceived` to stream chat content and `StatusChanged` to report activity or errors.
- Implement `PrepareMessage` by raising `EventReceived` with a `ChatPrepareMessageEvent(text, replaceExisting)` and
  returning `true`; the chat panel writes the text into the input box. The default implementation returns `false`.
- Set `BottomUiExtension` to a custom `Avalonia.Controls.Control` if you need extra UI (model
  selector, provider settings, etc.).
- Report which AI answered: set `ChatMessageEvent.Model` to the display name of the model that
  wrote the message, and `ChatIdleEvent.Model` for turns whose messages carry no model. The chat
  shows it beneath the message that ended the turn. `ChatSubAgentStartedEvent.Model` does the same
  for a delegated task, shown in the header of its block.
- Show images a tool returned with `ChatImageEvent` (encoded bytes plus MIME type, optional description and
  tool name). The chat shows them below the tool call, saves them under `<AppData>/Chat/Images/<sessionId>/`
  and deletes them with their chat. The Copilot chats raise it for image contents and binary results of tool
  calls, including images referenced through `session.binary_asset` events.
- Call `IChatManagerService.RegisterChatService` during module initialization.
- OneWare functions (tools from `IAiFunctionProvider`) report `AiFunctionEvent.SessionId` so the chat shows them in
  the right conversation. Put an object with a public string `SessionId` property (like the Copilot SDK's `ToolInvocation`) in
  `AIFunctionArguments.Context` when invoking them, and call
  `IAiFunctionProvider.CancelActiveFunctions(sessionId)` from `AbortAsync` to stop only your own session's tools.

Skeleton example:

```csharp
using System.ComponentModel;
using Avalonia.Controls;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;

public sealed class MyChatService : IChatService
{
    public string Name => "MyChat";
    public Control? BottomUiExtension => null;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? SessionReset;
    public event EventHandler<ChatEvent>? EventReceived;
    public event EventHandler<StatusEvent>? StatusChanged;

    public Task<bool> InitializeAsync()
    {
        StatusChanged?.Invoke(this, new StatusEvent("Ready"));
        return Task.FromResult(true);
    }

    public Task SendAsync(string prompt)
    {
        EventReceived?.Invoke(this, new ChatEvent(prompt));
        return Task.CompletedTask;
    }

    public Task AbortAsync() => Task.CompletedTask;
    public Task NewChatAsync() { SessionReset?.Invoke(this, EventArgs.Empty); return Task.CompletedTask; }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

public sealed class MyChatModule : OneWareModuleBase
{
    public override void Initialize(IServiceProvider serviceProvider)
    {
        serviceProvider.Resolve<IChatManagerService>()
            .RegisterChatService(new MyChatService());
    }
}
```

## AI agents and skills

Besides tools (`RegisterFunction`) and prompt additions (`RegisterPromptAddition`), a module can
contribute **agents** and **skills** through `IAiFunctionProvider`. They are applied when a chat
session is created, so register them from `Initialize`.

### Which one to use

All four mechanisms add knowledge or capability, but they differ in what they cost and when they
apply:

| Mechanism | Loaded | Cost | Use for |
| --- | --- | --- | --- |
| `RegisterPromptAddition` | Always | Permanent context in every turn | One or two sentences the AI must never miss ("this project targets an FPGA") |
| `RegisterFunction` | Always (declaration only) | Small, permanent | *Actions* — reading project state, running a toolchain |
| `RegisterSkill` / `RegisterSkillDirectory` | On demand, when the `Description` matches | None until used | *Knowledge* — file formats, workflows, conventions, reference material |
| `RegisterAgent` | On demand, in a separate context | None until used | *Multi-step work* that would otherwise flood the main conversation |

Rules of thumb:

- Prefer a **skill** over a prompt addition. Anything longer than a few lines belongs in a skill —
  prompt additions are paid for on every single turn, even when the user is doing something
  unrelated.
- Reach for an **agent** when the job is a self-contained task with many steps (build a dataset,
  migrate a project, diagnose a build). The sub-agent gets its own context window, so its
  intermediate steps do not pollute the main conversation.
- An agent still needs its knowledge from somewhere: keep the `Instructions` short (*how to
  behave*) and put reference material in skills, then list them in `Skills`.
- Don't create an agent just to add knowledge. If there is no multi-step workflow, a skill alone
  is cheaper and more likely to be used.

### Agents

An agent bundles domain knowledge with an optional tool/skill selection. The main chat agent reads
the `Description` to decide when to delegate a task to it, and then runs it with its own
`Instructions` as system prompt.

```csharp
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;

public sealed class OneAiModule : OneWareModuleBase
{
    public override void Initialize(IServiceProvider serviceProvider)
    {
        var ai = serviceProvider.Resolve<IAiFunctionProvider>();

        ai.RegisterAgent(new OneWareAiAgent
        {
            Name = "oneai-dataset",
            DisplayName = "OneAI Dataset",
            Description = "Use when the user wants to create, inspect or extend a OneAI dataset " +
                          "or work with .oneai files.",
            Instructions = """
                           You are an expert for OneAI datasets.
                           - A `.oneai` file describes the model, its inputs and the dataset layout.
                           - Always inspect the existing `.oneai` file before proposing changes.
                           - Label folders must match the class names declared in the `.oneai` file.
                           """,
            Skills = ["oneai-file-format"]
        });
    }
}
```

Optional members: `Tools` (restrict the agent to specific tool names), `Model` and
`ReasoningEffort` (overrides for this agent), and `Infer = false` if the main agent must not
delegate to it on its own.

Agents registered this way are *delegation targets*: they are used either automatically — the main
agent delegates when the request matches the `Description` — or because the user names it (*"use
the OneAI dataset agent to …"*). Write the `Description` for the first case: state *when* to use
the agent, not what it is. Their work is shown in the chat as a collapsible sub-agent block.

To add an agent the **user selects** for the whole conversation, use `IChatAgentService` instead
(see "Chat agents").

### Chat agents

`IChatAgentService` (src/OneWare.Essentials/Services/IChatAgentService.cs) holds the agents offered
in the picker below the chat input. OneWare ships three built-ins:

| Agent | Behaviour |
| --- | --- |
| `agent` | Full access: researches, edits files and runs tools |
| `plan` | Runs the turn in plan mode and works out a plan; workspace changes are blocked |
| `ask` | Answers questions; workspace changes are blocked |

The selected agent applies to every message sent while it is active: its `Instructions` are added
to the turn, `TurnMode` selects interactive or plan mode, and `IsReadOnly`/`Tools` are enforced
before a tool runs — a blocked tool call is denied, not just hidden from the model.

When a planning turn ends, the chat shows a **Plan ready** block with two choices: *Start
implementation* switches to the `agent` mode and lets the plan be carried out, *Update plan* keeps
planning. Chat services can raise that block themselves with `ChatPlanReadyEvent`; otherwise the
chat adds it at the end of a turn of a `ChatAgentTurnMode.Plan` agent.

Register an agent from a module:

```csharp
serviceProvider.Resolve<IChatAgentService>().RegisterAgent(new ChatAgentDefinition
{
    Id = "fpga-bringup",
    DisplayName = "FPGA Bring-up",
    Description = "Walks through pin planning, constraints and the first bitstream.",
    Instructions = "You guide the user through bringing up a new FPGA board. ...",
    Tools = ["readFile", "getActiveProject", "getAllErrors"]
});
```

Users can add agents without writing code by dropping a markdown file into `.github/agents/` of the
project (or into `<AppData>/Agents/` to have it available everywhere). The front matter is optional;
the body is used as the instructions:

```markdown
---
name: release-notes
displayName: Release Notes
description: Summarizes what changed since the last tag.
mode: plan            # "plan" or omitted for interactive
readOnly: true
tools: [readFile, getActiveProject]
model: claude-haiku-4.5
reasoningEffort: low
---

Summarize the changes since the last release tag, grouped by area.
```

File agents are re-read whenever the active project changes or a new chat is started.

### Skills

A skill is an instruction document that is loaded on demand when its `Description` matches the
task, which keeps the base context small. Define a skill in code:

```csharp
// Written to <AppData>/AI/Skills/<name>/SKILL.md
ai.RegisterSkill(new OneWareAiSkill
{
    Name = "oneai-file-format",
    Description = "Reference for the .oneai file format: sections, keys and allowed values.",
    Instructions = "# .oneai file format\n\n..."
});
```

For skills that ship scripts, templates or reference documents, register a **discovery root**
instead — a directory whose sub-directories each contain a `SKILL.md`:

```
MyPlugin/
└── Skills/                      <- register this path
    ├── oneai-dataset-tools/
    │   ├── SKILL.md
    │   └── convert.py
    └── oneai-validation/
        └── SKILL.md
```

```csharp
ai.RegisterSkillDirectory(Path.Combine(AppContext.BaseDirectory, "Skills"));
```

Each `SKILL.md` starts with YAML front matter, followed by the instructions in Markdown:

```markdown
---
name: "oneai-dataset-tools"
description: "Scripts for converting and validating OneAI datasets. Use when the user wants to import images into a dataset."
---

# OneAI dataset tools

Run `convert.py <source> <dataset>` to import a folder of images.
...
```

Make sure the files end up next to your plugin assembly, otherwise the directory won't exist at
runtime:

```xml
<ItemGroup>
  <None Include="Skills\**" CopyToOutputDirectory="PreserveNewest" />
</ItemGroup>
```

Names must be unique; registering an existing name replaces the previous agent or skill. Skill
directories generated from `RegisterSkill` are cleaned up automatically when a skill is renamed or
no longer registered.

### User skills, MCP servers and repository instructions

The GitHub Copilot, BYOK and OneWare Agents chats reuse Copilot CLI customization discovery.
They read the user's Copilot configuration directory (`COPILOT_HOME`, or `~/.copilot` by default),
including user skills. MCP servers come from OneWare's own list (see Connectors below); the servers in
`~/.copilot/mcp-config.json` are not started in OneWare chats but can be imported. Provider-specific chat
history remains separate.

Add arbitrary skill roots in **Settings > AI Chat > Copilot CLI > Additional Skill Directories**.
These are merged with plugin skill directories, not substituted for them. Paths can be absolute,
start with `~/`, or be relative to the active project. Missing directories are logged and skipped.
Start or reopen a chat after changing customization settings.

New and resumed sessions use the active project's root as their working directory, falling back to
the default projects directory if no project is active. The runtime discovers project skills and
repository instructions, including `AGENTS.md` and `.github/copilot-instructions.md`, from that context.
The assistant is also instructed to read scoped `AGENTS.md` files when working in subdirectories,
because OneWare's `readFile` tool replaces the CLI's built-in file viewer.

#### Connectors (IDE-wide MCP servers)

**Settings > AI Chat > Connectors** lists the MCP servers available in every chat, independent of the open
projects, for GitHub Copilot and OneWare Agents alike (both run on the Copilot CLI runtime). The same list opens
from the chat's ⋯ menu (*Manage MCP Servers…*). Each server can be added,
edited, enabled or disabled, tested, signed in to and removed. *Import…* adds the servers of an existing file
(Copilot CLI `mcpServers`, VS Code `servers` or Claude Code layout), and the editor fills its form from a
pasted snippet, e.g. from a server's README.

- **Storage**: `McpConnectorHub` (`src/OneWare.Copilot/Connectors`) owns `<AppData>/Copilot/mcp.json` in the
  Copilot CLI format (`mcpServers`), plus OneWare's fields `id`, `disabled`, `secretEnv` and `secretHeaders`.
  The file can be edited by hand (*Open mcp.json*); changes are picked up while OneWare runs, entries without
  an `id` get one, and a file with errors is reported without being overwritten.
- **Secrets**: environment variables and headers marked secret (the key toggle; credentials such as
  `Authorization` or `*_TOKEN` are marked automatically) are left out of `mcp.json` and stored as one
  `ISecretStore` entry per server (service `oneware-mcp`, account = the server's `id`). The OAuth client
  secret of a confidential app is stored there as well. Other values may reference `${VAR}`; the runtime
  expands them from its environment, and the editor warns about variables that are not set.
- **Environment**: OneWare starts the runtime with the login shell's environment (Linux/macOS, so tokens
  exported in `~/.profile`, `~/.bashrc` or `~/.zshrc` and tools such as nvm's `npx` are found when OneWare is
  started from a desktop launcher), overlaid with OneWare's own environment. `PATH` keeps the login shell's
  entries first. Secret values are never put into that environment, because every local server inherits it.
- **Sessions**: every chat gets the enabled servers, with their secrets filled in, as session MCP servers
  (`SessionConfig.McpServers`; SSE servers are started through `session.Rpc.Mcp.StartServerAsync`). The
  runtime does not persist them. Servers of the Copilot CLI user configuration are disabled in OneWare chats
  unless a connector has the same name, and the list offers to import them.
- **Live updates**: changing the list only touches the servers that changed in open chats (compared by a
  fingerprint of their resolved configuration): new ones are started, changed ones restarted, removed or
  disabled ones stopped.
- **Per chat**: the chat's ⋯ menu shows the servers of the current chat with their status, and turns servers
  off or on for that chat only. Problems (failed, sign-in required) show as a warning dot on the ⋯ button
  instead of being posted as chat messages.
- **Tool search**: chats enable the runtime's tool search (`SessionConfig.ToolSearch`), so servers with many
  tools (Microsoft 365 has about 400) are looked up on demand instead of filling the model's context. Above
  about 30 tools, MCP tools and plugin AI functions are deferred; the model finds them by name and
  description, so give plugin functions precise, searchable descriptions. Functions flagged
  `IOneWareAiFunction.AlwaysLoaded` (OneWare's file, terminal and IDE-context functions such as `readFile`,
  `editFile` and `runTerminalCommand`) are never deferred.
- **Sign-in**: nothing is checked automatically when the list opens; *Test Connection* starts a server in a
  separate helper session. *Sign In* runs the runtime's OAuth flow in the browser on the loopback redirect
  `http://127.0.0.1:41347/` (in an open chat, through that chat's session); the runtime keeps the tokens in the
  system keychain (`McpOAuthTokenStorage = Persistent`), and open chats reconnect. Only one sign-in runs at a
  time. Servers without dynamic client registration (e.g. Asana) need an OAuth app registered with the
  provider using that redirect URL: enter its client ID and, for confidential apps, its client secret under
  *Advanced*.

A project's own `.mcp.json` (or `.vscode/mcp.json`) is only loaded by the Copilot runtime for the working
directory, and only if the Copilot CLI trusts that folder. When an untrusted project has one, the chat asks
once whether to trust the folder and start its servers. OneWare does not start MCP servers from other open
projects.

#### Multiple open projects

The runtime only knows one working directory, so OneWare adds the following from the other open projects
itself and keeps open chats in sync while projects are opened or closed:

- **Skills** in `.github/skills`, `.agents/skills` and `.claude/skills` of every open project are added.
- **Instructions**: the root `AGENTS.md` and `.github/copilot-instructions.md` of the other projects
  are sent with the next message, together with the list of open projects. They are sent again only when the
  open projects or those files change.

MCP tools use the normal permission flow, including per-chat approvals and the selected approval
mode. Ask/Plan and other read-only agents only allow MCP tools that the server marks read-only
(`readOnlyHint`). Host-capable built-in CLI tools remain unavailable, and customization discovery does not
enable repository command hooks.

#### Auto routing tiers and HydraFusion

The GitHub Copilot chat starts the runtime with the `DYNAMIC_AUTO_TIERS` feature flag
(`COPILOT_CLI_ENABLED_FEATURE_FLAGS`, merged with flags already set) and enables the HydraFusion session
feature flags (`CopilotSessionConfiguration.ApplyFusion`). The tiers of the **Auto** model picker come from
`client.Rpc.Models.ListAsync` (`ModelList.Auto`) and include Fusion tiers when the account offers them
(`CopilotAutoTiers.Build`); if the runtime offers none, the built-in Default, Fast, Efficiency, Balance and
Intelligence tiers are used. BYOK and OneWare Agents chats always use the built-in tiers and never enable Fusion.

During a Fusion turn, the root phases stay in the normal message flow. Review phases (judge, critic, …) are shown
as sub-agent blocks named *Fusion &lt;phase&gt;*, with their model, verdict, duration and token usage
(`CopilotChatService.Fusion.cs`).

### Skills for external agents

Studio chat skills and functions are not automatically available to external agents. To contribute
skills for external agents, implement `IExternalAgentSkillProvider` in a public, non-abstract plugin
class with a public parameterless constructor. It is discovered independently of CLI and GUI modules:

```csharp
public sealed class ExternalSkills : IExternalAgentSkillProvider
{
    public IReadOnlyCollection<string> GetSkillDirectories()
    {
        var assemblyDirectory = Path.GetDirectoryName(typeof(ExternalSkills).Assembly.Location)
            ?? throw new InvalidOperationException("The plugin assembly has no directory.");
        return [Path.Combine(assemblyDirectory, "ExternalSkills")];
    }
}
```

Return absolute paths to existing discovery roots. Each direct child directory is a skill with a
`SKILL.md`; its name must match the `name` in the front matter and contain only lowercase letters,
digits, and single hyphens. The front matter must also contain a `description`. For example:

```text
ExternalSkills/
└── my-plugin-workflow/
    ├── SKILL.md
    └── references/
        └── guide.md
```

Include all files in the plugin package, not just Markdown:

```xml
<ItemGroup>
  <Content Include="ExternalSkills\**\*" CopyToOutputDirectory="PreserveNewest" />
</ItemGroup>
```

`oneware agent init` copies these directories to `~/.agents/skills/` and tracks their origin and
contents in `<OneWare documents directory>/oneware-skills.json`. Duplicate skill names are rejected;
unmanaged or locally edited skills are never overwritten or deleted. Unchanged skills are removed
after their extension is uninstalled and the command runs again. Skills from folders loaded with
`--modules` are also removed when that option is omitted on a subsequent run. Symbolic links are not
supported within skill directories. Design the skills for external agents: Studio chat functions
such as `fpga_*` are not made available by copying a skill.

For a provider compiled into Studio rather than shipped as an installed plugin, register it
explicitly with `CliModuleLoader.RegisterBuiltInSkillProvider<T>()` in
`studio/OneWare.Studio.Desktop/Cli/CliModuleLoader.cs`. Built-in skills are not automatically
removed as a result of a plugin uninstall.

### Combining agents and skills

`OneWareAiAgent.Skills` behaves differently from on-demand loading: the listed skills are
**eagerly injected** into the agent's context when it starts, resolved by name across all
registered skill directories. That makes it the right place for the material the agent always
needs, while everything situational stays discoverable on demand.

A typical plugin therefore registers:

1. one or more **skills** describing its file formats and workflows,
2. an **agent** whose `Instructions` describe the workflow and whose `Skills` preload the one
   reference it can't work without,
3. **tools** the agent can call, restricted via `OneWareAiAgent.Tools` if the agent should only
   see a subset.

The `Description` is what makes any of this get used — write it as *when to use this*, not *what
this is*. Skills and agents that are never selected cost nothing, but they also do nothing.
