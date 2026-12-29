using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using OneWare.Essentials.Controls;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;
using OneWare.Essentials.ViewModels;
using OneWare.ProjectSystem;
using OneWare.Settings.ViewModels;
using OneWare.UniversalFpgaProjectSystem.Models;
using OneWare.UniversalFpgaProjectSystem.Services;

namespace OneWare.UniversalFpgaProjectSystem.ViewModels;

public class UniversalFpgaProjectCreatorViewModel : FlexibleWindowViewModelBase
{
    private readonly TitledSetting _createNewFolderSetting;
    private readonly FolderPathSetting _folderPathSetting;
    private readonly FpgaService _fpgaService;
    private readonly ComboBoxSetting _loaderSetting;
    private readonly ILogger _logger;
    private readonly UniversalFpgaProjectManager _manager;

    private readonly TextBoxSetting _nameSetting;
    private readonly IProjectExplorerService _projectExplorerService;
    private readonly ComboBoxSearchSetting _templateSetting;
    private readonly ComboBoxSetting _toolchainSetting;

    public UniversalFpgaProjectCreatorViewModel(IPaths paths, IProjectExplorerService projectExplorerService,
        ILogger logger, FpgaService fpgaService, UniversalFpgaProjectManager manager)
    {
        _projectExplorerService = projectExplorerService;
        _fpgaService = fpgaService;
        _logger = logger;
        _manager = manager;
        Paths = paths;

        _nameSetting = new TextBoxSetting("Name", "", "Enter name...")
        {
            HoverDescription = "Set the name for the project"
        };

        _templateSetting = new ComboBoxSearchSetting("Template", "Empty",
            new[] { "Empty" }.Concat(fpgaService.Templates.Select(x => x.Name)).ToArray())
        {
            HoverDescription = "Set the template used for this project"
        };

        _folderPathSetting = new FolderPathSetting("Location",
            paths.ProjectsDirectory, "Enter path...", paths.ProjectsDirectory, Directory.Exists)
        {
            HoverDescription = "Set the location where the new project is created"
        };

        _createNewFolderSetting = new CheckBoxSetting("Create new Folder", true)
        {
            HoverDescription = "Set if a new folder should be created in the selected location"
        };

        _toolchainSetting = new ComboBoxSetting("Toolchain",
            fpgaService.Toolchains.FirstOrDefault()?.Id ?? "Unset",
            new[] { "Unset" }.Concat(fpgaService.Toolchains
                .Select(x => x.Id)).ToArray<object>())
        {
            HoverDescription = "Set the toolchain to use for the project (can be changed later)"
        };

        _loaderSetting = new ComboBoxSetting("Loader",
            fpgaService.Loaders.FirstOrDefault()?.Id ?? "Unset",
            new[] { "Unset" }.Concat(fpgaService.Loaders
                .Select(x => x.Id)).ToArray<object>())
        {
            HoverDescription = "Set the loader to use for the project (can be changed later)"
        };

        SettingsCollection.SettingModels.Add(_nameSetting);
        SettingsCollection.SettingModels.Add(_templateSetting);
        SettingsCollection.SettingModels.Add(_folderPathSetting);
        SettingsCollection.SettingModels.Add(_createNewFolderSetting);
        SettingsCollection.SettingModels.Add(_toolchainSetting);
        SettingsCollection.SettingModels.Add(_loaderSetting);
    }

    public IPaths Paths { get; }

    public SettingsCollectionViewModel SettingsCollection { get; } = new("Project Properties")
    {
        ShowTitle = false
    };

    public async Task SaveAsync(FlexibleWindow window)
    {
        var name = ((string)_nameSetting.Value).Trim();
        var folder = ((string)_folderPathSetting.Value).TrimEnd();
        var createNewFolder = (bool)_createNewFolderSetting.Value;

        if (string.IsNullOrWhiteSpace(name))
        {
            _logger.Error("Invalid project name!", null, true, true, window.Host);
            return;
        }

        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            _logger.Error("Invalid project folder!", null, true, true, window.Host);
            return;
        }

        try
        {
            if (createNewFolder)
            {
                folder = Path.Combine(folder, name);
                Directory.CreateDirectory(folder);
            }

            var projectFile = Path.Combine(folder, name + UniversalFpgaProjectRoot.ProjectFileExtension);

            if (File.Exists(projectFile))
            {
                _logger.Error($"The project {Path.GetFileName(projectFile)} already exists in this folder!", null, true,
                    true, window.Host);
                return;
            }

            var root = new UniversalFpgaProjectRoot(projectFile);
            root.Properties.AddToStringArray("include", ["*.vhd", "*.vhdl", "*.v", "*.vcd", "*.fst", "*.ghw", "vhdl_ls.toml"]);
            root.Properties.AddToStringArray("exclude", ["build"]);
            
            if (_fpgaService.Loaders.FirstOrDefault(x => x.Id == _loaderSetting.Value.ToString()) is { } loader)
                root.Loader = loader.Id;

            if (_fpgaService.Toolchains.FirstOrDefault(x => x.Id == _toolchainSetting.Value.ToString()) is { } tc)
            {
                root.Toolchain = tc.Id;
                tc.OnProjectCreated(root);
            }

            await _manager.SaveProjectAsync(root);

            // Load files that already exist in the folder
            await root.InitializeAsync();

            _projectExplorerService.AddProject(root);

            _projectExplorerService.ActiveProject = root;

            if (_fpgaService.Templates.FirstOrDefault(x => x.Name == _templateSetting.Value.ToString()) is { } template)
                template.FillTemplate(root);

            await _manager.SaveProjectAsync(root);

            root.IsExpanded = true;

            Close(window);
        }
        catch (Exception e)
        {
            _logger.Error(e.Message, e);
        }
    }
}