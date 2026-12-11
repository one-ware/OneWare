using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;

namespace OneWare.SoftwareProjectSystem.Services;

public class MakeExplorerContextMenu(
    IProjectExplorerService explorer,
    MakeExecutionService make,
    ILogger logger)
{
    public void Register() => explorer.RegisterConstructContextMenu(Construct);

    internal void Construct(IReadOnlyList<IProjectExplorerNode> selected, IList<MenuItemModel> items)
    {
        if (selected is not [IProjectFile file]) return;

        if (MakeSourceBuildResolver.IsSupportedSource(file.FullPath))
        {
            items.Add(new MenuItemModel("MakeSourceHex")
            {
                Header = "Build .hex",
                Command = new AsyncRelayCommand(() => RunSourceAsync(file))
            });
        }

        if (Path.GetFileName(file.FullPath) is not ("Makefile" or "makefile" or "GNUmakefile")) return;

        var menu = new MenuItemModel("MakeTargets")
        {
            Header = "Make Targets",
            Items = [new MenuItemModel("Loading") { Header = "Loading targets...", IsEnabled = false }]
        };
        items.Add(menu);
        _ = PopulateAsync(menu, file);
    }

    private async Task RunSourceAsync(IProjectFile file)
    {
        try
        {
            if (!await SaveProjectFilesAsync(file)) return;

            var rootPath = file.Root.RootFolderPath;
            var sourcePath = file.FullPath;
            var sourceBuild = await Task.Run(() =>
                MakeSourceBuildResolver.Resolve(rootPath, sourcePath));
            if (sourceBuild == null)
            {
                logger.Warning($"No Makefile found between '{file.FullPath}' and the project directory.");
                return;
            }

            await ExecuteAsync(sourceBuild.MakefilePath, sourceBuild.Target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or
                                      NotSupportedException)
        {
            logger.Error($"Could not build '{file.FullPath}': {e.Message}", e);
        }
    }

    internal async Task PopulateAsync(MenuItemModel menu, IProjectFile file)
    {
        try
        {
            var text = await File.ReadAllTextAsync(file.FullPath);
            var targets = await Task.Run(() => MakeTargetParser.Parse(text));
            menu.Items = new ObservableCollection<MenuItemModel>(targets.Select(target =>
                new MenuItemModel(target)
                {
                    Header = target,
                    Command = new AsyncRelayCommand(() => RunAsync(file, target))
                }));
            if (menu.Items.Count == 0)
                menu.Items.Add(new MenuItemModel("Empty") { Header = "No static targets found", IsEnabled = false });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.Error($"Could not read Makefile '{file.FullPath}': {e.Message}", e);
            menu.Items = [new MenuItemModel("Error") { Header = "Could not read Makefile", IsEnabled = false }];
        }
    }

    private async Task RunAsync(IProjectFile file, string target)
    {
        try
        {
            if (!await SaveProjectFilesAsync(file)) return;
            await ExecuteAsync(file.FullPath, target);
        }
        catch (Exception e)
        {
            logger.Error($"Could not run Make target '{target}': {e.Message}", e);
        }
    }

    private async Task<bool> SaveProjectFilesAsync(IProjectFile file)
    {
        if (await explorer.SaveOpenFilesForProjectAsync(file.Root)) return true;
        logger.Warning("Make was not started because project files could not be saved.");
        return false;
    }

    private async Task ExecuteAsync(string makefile, string target)
    {
        var result = await make.ExecuteAsync(makefile, target, Path.GetFileName(makefile));
        if (!result.Success) logger.Error(result.Message ?? "Make failed.");
    }
}
