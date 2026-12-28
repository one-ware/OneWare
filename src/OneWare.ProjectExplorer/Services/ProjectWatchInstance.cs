using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using Microsoft.Extensions.Logging;
using OneWare.Essentials.Extensions;
using OneWare.Essentials.Helpers;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;

namespace OneWare.ProjectExplorer.Services;

public class ProjectWatchInstance : IDisposable
{
    private readonly FileSystemWatcher _fileSystemWatcher;
    private readonly Lock _gate = new();
    private readonly ILogger _logger;
    private readonly IMainDockService _mainDockService;
    private readonly FileSystemWatcher? _parentWatcher;
    private readonly List<FileSystemEventArgs> _pending = new();
    private readonly IProjectExplorerService _projectExplorerService;
    private readonly IProjectRoot _root;
    private readonly IDisposable? _settingSubscription;
    private bool _isProcessing;
    private DispatcherTimer? _timer;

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

        // Events were lost, e.g. because too many files changed at once
        _fileSystemWatcher.Error += (_, _) => Dispatcher.UIThread.Post(() => _ = _root.RefreshAsync(true));

        // A drive has no parent
        if (Directory.GetParent(root.FullPath) is { } parent)
            _parentWatcher = CreateParentWatcher(root, parent.FullName);

        try
        {
            _settingSubscription = settingsService.GetSettingObservable<bool>("Editor_DetectExternalChanges").Subscribe(x =>
            {
                _fileSystemWatcher.EnableRaisingEvents = x;
                _parentWatcher?.EnableRaisingEvents = x;

                _timer?.Stop();
                if (!x) return;
                _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background,
                    (_, _) => _ = ProcessChangesAsync());
                _timer.Start();
            });
        }
        catch (Exception e)
        {
            _logger.Error(e.Message, e);
        }
    }

    private static FileSystemWatcher CreateParentWatcher(IProjectRoot root, string parentPath)
    {
        var watcher = new FileSystemWatcher(parentPath)
        {
            NotifyFilter = NotifyFilters.DirectoryName
        };

        watcher.Renamed += (_, e) =>
        {
            if (string.Equals(e.OldFullPath, root.FullPath, StringComparison.OrdinalIgnoreCase))
                // root was renamed, we detect is as it was deleted
                Dispatcher.UIThread.Post(() =>
                {
                    root.LoadingFailed = true;
                    root.IsExpanded = false;
                });
        };

        watcher.Deleted += (_, e) =>
        {
            if (string.Equals(e.FullPath, root.FullPath, StringComparison.OrdinalIgnoreCase))
                // root was deleted
                Dispatcher.UIThread.Post(() =>
                {
                    root.LoadingFailed = true;
                    root.IsExpanded = false;
                });
        };

        return watcher;
    }

    public void Dispose()
    {
        _settingSubscription?.Dispose();
        _timer?.Stop();
        _fileSystemWatcher.Dispose();
        _parentWatcher?.Dispose();
    }

    private void File_Changed(object source, FileSystemEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(e.FullPath)) return;
        if (IsIgnored(e.FullPath) && (e is not RenamedEventArgs renamed || IsIgnored(renamed.OldFullPath))) return;
        lock (_gate)
        {
            _pending.Add(e);
        }
    }

    private async Task ProcessChangesAsync()
    {
        if (_isProcessing) return;

        FileSystemEventArgs[] batch;
        lock (_gate)
        {
            if (_pending.Count == 0) return;
            batch = _pending.ToArray();
            _pending.Clear();
        }

        _isProcessing = true;
        try
        {
            foreach (var rename in batch.OfType<RenamedEventArgs>())
                HandleRenameForOpenFiles(rename.OldFullPath, rename.FullPath);

            var touchedFiles = batch
                .Where(x => x.ChangeType != WatcherChangeTypes.Deleted)
                .Select(x => x.FullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase);

            foreach (var path in touchedFiles)
                await HandleFileTouchAsync(path);

            foreach (var folder in GetChangedFolders(batch))
                await folder.RefreshAsync();
        }
        catch (Exception e)
        {
            _logger.Error(e.Message, e);
        }
        finally
        {
            _isProcessing = false;
        }
    }

    /// <summary>
    ///     Loaded folders whose content may have changed. For changes inside folders that are not loaded this is the
    ///     closest loaded parent, because it may have to show or hide the folder.
    /// </summary>
    private HashSet<IProjectFolder> GetChangedFolders(IEnumerable<FileSystemEventArgs> batch)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var e in batch)
        {
            // The content of a file does not matter for the tree
            if (e.ChangeType == WatcherChangeTypes.Changed) continue;

            if (Path.GetDirectoryName(e.FullPath) is { } parent) paths.Add(parent);
            if (e is RenamedEventArgs renamed && Path.GetDirectoryName(renamed.OldFullPath) is { } oldParent)
                paths.Add(oldParent);
        }

        var folders = new HashSet<IProjectFolder>();
        foreach (var path in paths)
        {
            var relativePath = SafeRelative(path);
            while (!string.IsNullOrEmpty(relativePath) && _root.GetLoadedEntry(relativePath) is not IProjectFolder)
                relativePath = Path.GetDirectoryName(relativePath);

            if (relativePath == null) continue;
            folders.Add(_root.GetLoadedEntry(relativePath) as IProjectFolder ?? _root);
        }

        return folders;
    }

    private async Task HandleFileTouchAsync(string path)
    {
        try
        {
            var openTab = _mainDockService.OpenFiles
                .FirstOrDefault(x => x.Key.EqualPaths(path));

            if (openTab.Value != null && File.Exists(path) &&
                File.GetLastWriteTime(path) > openTab.Value.LastSaveTime)
                openTab.Value.InitializeContent();

            if (_root is IProjectRootWithFile project && project.ProjectFilePath.EqualPaths(path) &&
                File.Exists(path) && File.GetLastWriteTime(path) > project.LastSaveTime)
                await _projectExplorerService.ReloadProjectAsync(project);
        }
        catch (Exception e)
        {
            _logger.Error(e.Message, e);
        }
    }

    // Also moves the tabs of files inside a renamed folder
    private void HandleRenameForOpenFiles(string oldPath, string newPath)
    {
        if (!Path.Exists(newPath)) return;

        var folderPrefix = oldPath + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

        foreach (var document in _mainDockService.OpenFiles.Values.ToArray())
        {
            var path = document.FullPath;
            string newDocumentPath;

            if (path.EqualPaths(oldPath)) newDocumentPath = newPath;
            else if (path.StartsWith(folderPrefix, comparison))
                newDocumentPath = Path.Combine(newPath, path[folderPrefix.Length..]);
            else continue;

            if (!File.Exists(newDocumentPath)) continue;

            _mainDockService.UnregisterOpenFile(path);
            _mainDockService.RegisterOpenFile(newDocumentPath, document);
            document.FullPath = newDocumentPath;
            document.InitializeContent();
        }
    }

    private string? SafeRelative(string fullPath)
    {
        try
        {
            var relativePath = Path.GetRelativePath(_root.RootFolderPath, fullPath);
            if (relativePath == ".") return string.Empty;
            return relativePath == ".." || relativePath.StartsWith(".." + Path.DirectorySeparatorChar) ||
                   Path.IsPathRooted(relativePath)
                ? null
                : relativePath;
        }
        catch
        {
            return null;
        }
    }

    private bool IsIgnored(string fullPath)
    {
        return SafeRelative(fullPath) is not { } relativePath || HiddenFiles.IsIgnoredPath(relativePath);
    }
}
