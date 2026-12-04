using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using Microsoft.Extensions.Logging;
using OneWare.Essentials.Extensions;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;

namespace OneWare.ProjectExplorer.Services;

public class ProjectWatchInstance : IDisposable
{
    private readonly FileSystemWatcher _fileSystemWatcher;
    private readonly Lock _gate = new();
    private readonly ILogger _logger;
    private readonly IMainDockService _mainDockService;
    private readonly FileSystemWatcher _parentWatcher;
    private readonly List<FileSystemEventArgs> _pending = new();
    private readonly IProjectExplorerService _projectExplorerService;
    private readonly IProjectRoot _root;
    private DispatcherTimer? _timer;
    private volatile bool _processing;

    public ProjectWatchInstance(IProjectRoot root, IProjectExplorerService projectExplorerService,
        IMainDockService mainDockService, ISettingsService settingsService, ILogger logger)
    {
        _root = root;
        _projectExplorerService = projectExplorerService;
        _mainDockService = mainDockService;
        _logger = logger;

        _fileSystemWatcher = new FileSystemWatcher(root.FullPath.TrimEnd())
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName,
            IncludeSubdirectories = true,
        };

        _fileSystemWatcher.Changed += File_Changed;
        _fileSystemWatcher.Deleted += File_Changed;
        _fileSystemWatcher.Renamed += File_Changed;
        _fileSystemWatcher.Created += File_Changed;

        _fileSystemWatcher.Error += (_, _) => _ = Task.Run(FullResyncAsync);

        var parent = Directory.GetParent(root.FullPath)!;

        _parentWatcher = new FileSystemWatcher(parent.FullName)
        {
            NotifyFilter = NotifyFilters.DirectoryName
        };

        _parentWatcher.Renamed += (_, e) =>
        {
            if (string.Equals(e.OldFullPath, root.FullPath, StringComparison.OrdinalIgnoreCase))
                // root was renamed, we detect is as it was deleted
                Dispatcher.UIThread.Post(() =>
                {
                    root.LoadingFailed = true;
                    root.IsExpanded = false;
                });
        };

        _parentWatcher.Deleted += (_, e) =>
        {
            if (string.Equals(e.FullPath, root.FullPath, StringComparison.OrdinalIgnoreCase))
                // root was deleted
                Dispatcher.UIThread.Post(() =>
                {
                    root.LoadingFailed = true;
                    root.IsExpanded = false;
                });
        };
        _parentWatcher.Error += (_, _) => _ = Task.Run(FullResyncAsync);

        try
        {
            settingsService.GetSettingObservable<bool>("Editor_DetectExternalChanges").Subscribe(x =>
            {
                _fileSystemWatcher.EnableRaisingEvents = x;
                _parentWatcher.EnableRaisingEvents = x;

                _timer?.Stop();
                if (!x) return;
                _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (_, _) =>
                {
                    ProcessChanges();
                });
                _timer.Start();
            });
        }
        catch (Exception e)
        {
            _logger.Error(e.Message, e);
        }
    }

    public void Dispose()
    {
        _timer?.Stop();
        _fileSystemWatcher.Dispose();
        _parentWatcher.Dispose();
    }

    private void File_Changed(object source, FileSystemEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(e.FullPath)) return;
        if (IsHiddenPath(e.FullPath)) return;
        lock (_gate)
        {
            _pending.Add(e);
        }
    }

    private void ProcessChanges()
    {
        // A batch can take longer than the timer interval (large folders); overlapping batches would
        // queue up UI work faster than it drains. Pending events simply wait for the next tick.
        if (_processing) return;

        List<FileSystemEventArgs> batch;
        lock (_gate)
        {
            if (_pending.Count == 0) return;
            batch = new List<FileSystemEventArgs>(_pending);
            _pending.Clear();
        }

        _processing = true;
        _ = Task.Run(async () =>
        {
            try
            {
                var plan = BuildPlan(batch);
                await ApplyPlanAsync(plan);
            }
            catch (Exception e)
            {
                _logger.Error(e.Message, e);
            }
            finally
            {
                _processing = false;
            }
        });
    }

    // Runs off the UI thread, so it must not touch the loaded project tree (its child collections are
    // modified on the UI thread). Tree lookups happen in ApplyPlanAsync on the UI thread.
    private FsPlan BuildPlan(IEnumerable<FileSystemEventArgs> events)
    {
        var removals = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var upsertTrees = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var upsertEntries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var touchEntries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var reconcileParents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var renames = new List<RenameChange>();
        var renameKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var e in events.OfType<RenamedEventArgs>())
        {
            var oldPath = e.OldFullPath;
            var newPath = e.FullPath;

            if (!string.IsNullOrWhiteSpace(oldPath))
            {
                MarkRemoval(oldPath, removals);
                MarkParent(oldPath, reconcileParents);
            }

            if (!string.IsNullOrWhiteSpace(newPath))
            {
                MarkUpsert(newPath, upsertTrees, upsertEntries, reconcileParents);
                MarkParent(newPath, reconcileParents);
            }

            if (!string.IsNullOrWhiteSpace(oldPath) && !string.IsNullOrWhiteSpace(newPath) &&
                !oldPath.Equals(newPath, StringComparison.OrdinalIgnoreCase))
            {
                var key = $"{oldPath}\0{newPath}";
                if (renameKeys.Add(key))
                    renames.Add(new RenameChange(oldPath, newPath));
            }
        }

        foreach (var e in events.Where(x => x is not RenamedEventArgs))
        {
            switch (e.ChangeType)
            {
                case WatcherChangeTypes.Deleted:
                    MarkRemoval(e.FullPath, removals);
                    MarkParent(e.FullPath, reconcileParents);
                    break;
                case WatcherChangeTypes.Created:
                    MarkUpsert(e.FullPath, upsertTrees, upsertEntries, reconcileParents);
                    MarkParent(e.FullPath, reconcileParents);
                    break;
                case WatcherChangeTypes.Changed:
                    if (File.Exists(e.FullPath))
                        touchEntries.Add(e.FullPath);
                    else
                        MarkParent(e.FullPath, reconcileParents);
                    break;
            }
        }

        touchEntries.ExceptWith(removals.Where(x => !upsertEntries.Contains(x) && !upsertTrees.Contains(x)));

        return new FsPlan(removals, upsertTrees, upsertEntries, touchEntries, reconcileParents, renames);
    }

    private async Task ApplyPlanAsync(FsPlan plan)
    {
        foreach (var rename in plan.Renames)
            await HandleRenameForOpenFileAsync(rename.OldPath, rename.NewPath);

        foreach (var path in plan.TouchEntries.Concat(plan.UpsertEntries))
            await HandleFileTouchAsync(path);

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            foreach (var path in plan.Removals)
                RemoveLoadedEntry(path, plan.UpsertTrees, plan.UpsertEntries);
        });

        foreach (var tree in plan.UpsertTrees)
            await UpsertPathAsync(tree);

        foreach (var entry in plan.UpsertEntries)
            await UpsertPathAsync(entry);

        foreach (var parent in plan.ReconcileParents)
            await ReconcileFolderAsync(parent);
    }

    private async Task HandleFileTouchAsync(string path)
    {
        try
        {
            var relativePath = SafeRelative(path);
            var (openFile, project) = await Dispatcher.UIThread.InvokeAsync(() => (
                _mainDockService.OpenFiles.FirstOrDefault(x => x.Key.EqualPaths(path)).Value,
                relativePath != null ? _root.GetLoadedEntry(relativePath) as IProjectRootWithFile : null));

            if (openFile != null && File.Exists(path))
            {
                var lastWriteTime = File.GetLastWriteTime(path);
                if (lastWriteTime > openFile.LastSaveTime)
                    await Dispatcher.UIThread.InvokeAsync(openFile.InitializeContent);
            }

            if (project != null)
            {
                if (File.Exists(project.ProjectFilePath))
                {
                    var lastWrite = File.GetLastWriteTime(project.FullPath);
                    if (lastWrite > project.LastSaveTime)
                    {
                        await Dispatcher.UIThread.InvokeAsync(() =>
                            _projectExplorerService.ReloadProjectAsync(project));
                    }
                }
            }

            if (_root.ProjectPath.EqualPaths(path) && !File.Exists(path))
                await Dispatcher.UIThread.InvokeAsync(() => _root.LoadingFailed = true);
        }
        catch
        {
        }
    }

    private async Task HandleRenameForOpenFileAsync(string oldPath, string newPath)
    {
        try
        {
            var openTab = await Dispatcher.UIThread.InvokeAsync(() =>
                _mainDockService.OpenFiles.FirstOrDefault(x => x.Key.EqualPaths(oldPath)));

            if (openTab.Value == null) return;
            if (!File.Exists(newPath) && !Directory.Exists(newPath)) return;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _mainDockService.OpenFiles.Remove(openTab.Key);
                _mainDockService.OpenFiles[newPath] = openTab.Value;
                openTab.Value.FullPath = newPath;
                openTab.Value.InitializeContent();
            });
        }
        catch
        {
        }
    }

    private void RemoveLoadedEntry(string fullPath, HashSet<string> upsertTrees, HashSet<string> upsertEntries)
    {
        var relativePath = SafeRelative(fullPath);
        if (relativePath == null || string.IsNullOrEmpty(relativePath)) return;

        var entry = _root.GetLoadedEntry(relativePath);
        if (entry == null) return;

        // Deleted and recreated as the same kind of entry within one batch: keep it.
        var recreated = entry is IProjectFolder
            ? upsertTrees.Contains(fullPath)
            : upsertEntries.Contains(fullPath);
        if (!recreated) entry.TopFolder?.Remove(entry);
    }

    private async Task UpsertPathAsync(string fullPath)
    {
        var relativePath = SafeRelative(fullPath);
        if (relativePath == null) return;
        if (!_root.IsPathIncluded(relativePath)) return;

        if (!File.Exists(fullPath) && !Directory.Exists(fullPath)) return;

        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(fullPath);
        }
        catch
        {
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (_root.GetLoadedEntry(relativePath) != null) return;

            EnsureParentChain(relativePath);

            var parentRel = Path.GetDirectoryName(relativePath);
            var parentFolder = string.IsNullOrWhiteSpace(parentRel)
                ? _root as IProjectFolder
                : _root.GetLoadedEntry(parentRel) as IProjectFolder;

            if (parentFolder == null) return;

            parentFolder.IsExpanded = true;

            if (attributes.HasFlag(FileAttributes.Directory))
                _root.AddFolder(relativePath);
            else
                _root.AddFile(relativePath);
        });
    }

    private void EnsureParentChain(string relativePath)
    {
        var parentRel = Path.GetDirectoryName(relativePath);
        if (string.IsNullOrWhiteSpace(parentRel)) return;

        var stack = new Stack<string>();
        var current = parentRel;

        while (!string.IsNullOrWhiteSpace(current) && _root.GetLoadedEntry(current) is not IProjectFolder)
        {
            stack.Push(current);
            current = Path.GetDirectoryName(current);
        }

        while (stack.Count > 0)
        {
            var folderRel = stack.Pop();
            var fullFolderPath = Path.Combine(_root.RootFolderPath, folderRel);
            if (!Directory.Exists(fullFolderPath)) continue;
            _root.AddFolder(folderRel);
        }
    }

    // Folders can hold thousands of files (datasets, generated output) and are reconciled on every
    // watcher batch. All disk access and set comparisons therefore run off the UI thread; the UI
    // thread only snapshots the children and applies the resulting difference.
    private async Task ReconcileFolderAsync(string fullParentPath)
    {
        var parentRel = SafeRelative(fullParentPath);
        if (parentRel == null) return;

        IProjectFolder? parentEntry = null;
        List<IProjectEntry> children = [];
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (_root.GetLoadedEntry(parentRel) is not IProjectFolder { IsExpanded: true } folder) return;
            parentEntry = folder;
            children = folder.Children?.OfType<IProjectEntry>().ToList() ?? [];
        });

        if (parentEntry == null) return;

        string[] diskDirs;
        string[] diskFiles;
        try
        {
            if (!Directory.Exists(fullParentPath)) return;
            diskDirs = Directory.GetDirectories(fullParentPath);
            diskFiles = Directory.GetFiles(fullParentPath);
        }
        catch
        {
            return;
        }

        var loadedNames = new HashSet<string>(children.Select(x => x.Name), StringComparer.OrdinalIgnoreCase);
        var diskNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in diskDirs.Concat(diskFiles))
            diskNames.Add(Path.GetFileName(path));

        // The listing may be older than an entry added in the meantime, so missing entries are verified.
        var removed = children
            .Where(child => !diskNames.Contains(child.Name))
            .Where(child =>
            {
                var childFull = Path.Combine(_root.RootFolderPath, child.RelativePath);
                return !File.Exists(childFull) && !Directory.Exists(childFull);
            })
            .ToList();

        List<string> NewIncluded(IEnumerable<string> paths) => paths
            .Where(path => !loadedNames.Contains(Path.GetFileName(path)))
            .Select(SafeRelative)
            .Where(rel => rel != null && _root.IsPathIncluded(rel))
            .Select(rel => rel!)
            .ToList();

        var addedFolders = NewIncluded(diskDirs);
        var addedFiles = NewIncluded(diskFiles);

        if (removed.Count == 0 && addedFolders.Count == 0 && addedFiles.Count == 0) return;

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            foreach (var child in removed)
                if (parentEntry.Children?.Contains(child) == true)
                    parentEntry.Remove(child);

            var current = new HashSet<string>(
                parentEntry.Children?.OfType<IProjectEntry>().Select(x => x.Name) ?? [],
                StringComparer.OrdinalIgnoreCase);

            // GetLoadedEntry also resolves special entries (the project file maps to the root itself).
            foreach (var rel in addedFolders)
                if (current.Add(Path.GetFileName(rel)) && _root.GetLoadedEntry(rel) == null)
                    _root.AddFolder(rel);

            foreach (var rel in addedFiles)
                if (current.Add(Path.GetFileName(rel)) && _root.GetLoadedEntry(rel) == null)
                    _root.AddFile(rel);
        });
    }

    private Task FullResyncAsync()
    {
        return ReconcileFolderAsync(_root.RootFolderPath);
    }

    private void MarkParent(string fullPath, HashSet<string> parents)
    {
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(dir)) parents.Add(dir);
    }

    private void MarkRemoval(string fullPath, HashSet<string> removals)
    {
        if (SafeRelative(fullPath) != null) removals.Add(fullPath);
    }

    private void MarkUpsert(string fullPath, HashSet<string> upsertTrees, HashSet<string> upsertEntries,
        HashSet<string> reconcileParents)
    {
        if (Directory.Exists(fullPath))
            upsertTrees.Add(fullPath);
        else if (File.Exists(fullPath))
            upsertEntries.Add(fullPath);
        else
            MarkParent(fullPath, reconcileParents);
    }

    private string? SafeRelative(string fullPath)
    {
        try
        {
            if (!fullPath.StartsWith(_root.RootFolderPath, StringComparison.OrdinalIgnoreCase))
                return null;
            return Path.GetRelativePath(_root.RootFolderPath, fullPath);
        }
        catch
        {
            return null;
        }
    }

    private bool IsHiddenPath(string fullPath)
    {
        var relative = SafeRelative(fullPath);
        if (string.IsNullOrWhiteSpace(relative)) return false;

        var segments = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        foreach (var segment in segments)
            if (segment.StartsWith('.'))
                return true;

        return false;
    }

    private sealed record FsPlan(
        HashSet<string> Removals,
        HashSet<string> UpsertTrees,
        HashSet<string> UpsertEntries,
        HashSet<string> TouchEntries,
        HashSet<string> ReconcileParents,
        List<RenameChange> Renames
    );

    private sealed record RenameChange(string OldPath, string NewPath);
}
