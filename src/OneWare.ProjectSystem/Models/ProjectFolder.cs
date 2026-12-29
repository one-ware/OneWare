using System.Collections.ObjectModel;
using System.IO.Enumeration;
using System.Linq;
using System.Threading;
using Microsoft.Extensions.Logging;
using OneWare.Essentials.Extensions;
using OneWare.Essentials.Helpers;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;

namespace OneWare.ProjectSystem.Models;

public class ProjectFolder : ProjectEntry, IProjectFolder
{
    private IconModel DefaultFolderClosedIconModel => field ??= new IconModel("VsImageLib.Folder16X");

    private IconModel DefaultFolderOpenIconModel => field ??= new IconModel("VsImageLib.FolderOpen16X");

    private static readonly ExplorerNameComparer ExplorerNameComparer = ExplorerNameComparer.Instance;

    private CancellationTokenSource? _loadCancellation;

    // Stays set until a load has finished, because a newer load may overtake the one that asked for it
    private bool _removeExcluded;

    protected ProjectFolder(string header, IProjectFolder? topFolder) : base(header,
        topFolder)
    {
        InitFolder();
    }

    public void Add(IProjectEntry entry)
    {
        entry.TopFolder = this;
        Insert(entry);
    }

    public void Remove(IProjectEntry entry)
    {
        Children?.Remove(entry);

        //Collapse folder if empty
        if (Children?.Count == 0)
        {
            IsExpanded = false;

            if (!Root.IsPathIncluded(RelativePath))
            {
                TopFolder?.Remove(this);
            }
        }
    }

    public void SetIsExpanded(bool newValue)
    {
        IsExpanded = newValue;
    }

    public IProjectFile AddFile(string relativePath, bool createNew = false)
    {
        var split = relativePath.LastIndexOf(Path.DirectorySeparatorChar);

        if (split > 0)
        {
            var folderPath = relativePath[..split];
            var pf = AddFolder(folderPath);
            return pf.AddFile(relativePath.Substring(split + 1, relativePath.Length - split - 1), createNew);
        }

        if (!createNew && SearchEntries(relativePath) is ProjectFile file) return file;

        var fullPath = Path.Combine(FullPath, relativePath);

        if (createNew)
        {
            fullPath = fullPath.CheckNameFile();
            relativePath = Path.GetFileName(fullPath);
        }

        var projFile = ConstructNewProjectFile(relativePath, this);

        if (!File.Exists(fullPath))
        {
            if (createNew)
            {
                try
                {
                    PlatformHelper.CreateFile(fullPath);
                }
                catch (Exception e)
                {
                    ContainerLocator.Container.Resolve<ILogger>()?.Error(e.Message, e);
                }
            }
            else
            {
                projFile.LoadingFailed = true;
            }
        }

        SetIsHidden(projFile, HiddenFiles.IsHidden(fullPath));
        Insert(projFile);
        return projFile;
    }

    public IProjectFolder AddFolder(string relativePath, bool createNew = false)
    {
        var split = relativePath.IndexOf(Path.DirectorySeparatorChar);
        if (split >= 1)
        {
            var folderName = relativePath[..split];
            if (SearchEntries(folderName) is ProjectFolder existing)
                return existing.AddFolder(relativePath.Remove(0, folderName.Length + 1), createNew);

            var created = AddFolder(folderName);
            return created.AddFolder(relativePath.Remove(0, folderName.Length + 1), createNew);
        }

        if (!createNew && SearchEntries(relativePath) is ProjectFolder existingFolder) return existingFolder;

        var fullPath = Path.Combine(FullPath, relativePath);
        if (createNew)
        {
            fullPath = fullPath.CheckNameDirectory();
            relativePath = Path.GetFileName(fullPath);
        }

        if (!Directory.Exists(fullPath))
        {
            try
            {
                Directory.CreateDirectory(fullPath);
            }
            catch (Exception e)
            {
                ContainerLocator.Container.Resolve<ILogger>()?.Error(e.Message, e);
            }
        }

        var pf = ConstructNewProjectFolder(relativePath, this);

        SetIsHidden(pf, HiddenFiles.IsHidden(fullPath));
        Insert(pf);
        return pf;
    }

    public virtual IProjectEntry? GetLoadedEntry(string relativePath)
    {
        var split = relativePath.IndexOf(Path.DirectorySeparatorChar);

        if (split > -1)
        {
            var subFolder = SearchEntries(relativePath[..split]) as IProjectFolder;
            return subFolder?.GetLoadedEntry(relativePath.Remove(0, split + 1));
        }

        return SearchEntries(relativePath);
    }

    private IProjectEntry? SearchEntries(string relativePath)
    {
        if (relativePath is "" or ".") return this;

        if (Children == null) return null;

        foreach (var i in Children.OfType<IProjectEntry>())
            if (relativePath.Equals(i.Name, StringComparison.OrdinalIgnoreCase))
                return i;

        return null;
    }

    private void Insert(IProjectEntry entry)
    {
        Children ??= new ObservableCollection<IProjectExplorerNode>();

        // Entries usually arrive in order, so check the end first
        var index = Children.Count;
        if (index > 0 && CompareEntries(entry, Children[^1]) < 0)
        {
            index = 0;
            while (CompareEntries(entry, Children[index]) > 0) index++;
        }

        Children.Insert(index, entry);
        entry.TopFolder = this;
    }

    private static int CompareEntries(IProjectExplorerNode x, IProjectExplorerNode y)
    {
        // Folders first
        var result = (x is ProjectFolder ? 0 : 1).CompareTo(y is ProjectFolder ? 0 : 1);
        return result != 0 ? result : ExplorerNameComparer.Compare(x.Header, y.Header);
    }

    private static void SetIsHidden(IProjectEntry entry, bool isHidden)
    {
        if (entry is ProjectEntry projectEntry) projectEntry.IsHidden = isHidden;
    }

    protected virtual IProjectFolder ConstructNewProjectFolder(string path, IProjectFolder topFolder)
    {
        return new ProjectFolder(path, topFolder);
    }

    protected virtual IProjectFile ConstructNewProjectFile(string path, IProjectFolder topFolder)
    {
        return new ProjectFile(path, topFolder);
    }

    public IProjectEntry? GetEntry(string? relativePath)
    {
        if (relativePath == null) return null;

        if (HiddenFiles.IsIgnoredPath(relativePath) ||
            !Root.IsPathIncluded(Path.Combine(RelativePath, relativePath)))
            return null;

        if (GetLoadedEntry(relativePath) is { } loaded) return loaded;

        // Create it in the visual tree and return it.
        var fullPath = Path.Combine(FullPath, relativePath);
        if (Directory.Exists(fullPath)) return AddFolder(relativePath);
        return File.Exists(fullPath) ? AddFile(relativePath) : null;
    }

    public virtual IProjectFile? GetFile(string? relativePath)
    {
        return GetEntry(relativePath) as IProjectFile;
    }

    public virtual IProjectFolder? GetFolder(string? relativePath)
    {
        return GetEntry(relativePath) as IProjectFolder;
    }

    public virtual IEnumerable<string> GetFiles(string searchPattern = "*", bool recursive = true)
    {
        return GetFiles(searchPattern, recursive, false);
    }

    public virtual IEnumerable<string> GetFiles(string searchPattern, bool recursive, bool includeHidden)
    {
        var root = Root;
        var fullPath = FullPath;

        foreach (var file in EnumerateEntries(searchPattern, recursive, includeHidden))
        {
            if (file.IsDirectory) continue;
            if (root.IsPathIncluded(Path.GetRelativePath(root.RootFolderPath, file.FullPath)))
                yield return Path.GetRelativePath(fullPath, file.FullPath);
        }
    }

    public IEnumerable<string> GetDirectories(string searchPattern = "*", bool recursive = true)
    {
        var root = Root;
        var fullPath = FullPath;

        foreach (var directory in EnumerateEntries(searchPattern, recursive, false))
            if (directory.IsDirectory && ContainsIncludedFiles(root, directory.FullPath, false))
                yield return Path.GetRelativePath(fullPath, directory.FullPath);
    }

    private IEnumerable<HiddenFileEntry> EnumerateEntries(string searchPattern, bool recursive, bool includeHidden)
    {
        var root = Root;
        // The pattern may start with a folder, e.g. src/*.vhd
        var directory = Path.Combine(FullPath, Path.GetDirectoryName(searchPattern) ?? string.Empty);
        var namePattern = Path.GetFileName(searchPattern);

        return HiddenFiles.Enumerate(directory, includeHidden, recursive
                ? path => !root.IsDirectoryExcluded(Path.GetRelativePath(root.RootFolderPath, path))
                : null)
            .Where(x => namePattern is "*" or "*.*" ||
                        FileSystemName.MatchesSimpleExpression(namePattern, Path.GetFileName(x.FullPath),
                            !OperatingSystem.IsLinux()));
    }

    private static bool ContainsIncludedFiles(IProjectRoot root, string directory, bool includeHidden)
    {
        var relativePath = Path.GetRelativePath(root.RootFolderPath, directory);
        if (root.IsPathIncluded(relativePath)) return true;
        if (root.IsDirectoryExcluded(relativePath)) return false;

        return HiddenFiles.Enumerate(directory, includeHidden,
                path => !root.IsDirectoryExcluded(Path.GetRelativePath(root.RootFolderPath, path)))
            .Any(x => !x.IsDirectory && root.IsPathIncluded(Path.GetRelativePath(root.RootFolderPath, x.FullPath)));
    }

    private void InitFolder()
    {
        OnIsExpandedChanged(false);
    }

    public override void OnIsExpandedChanged(bool isExpanded)
    {
        base.OnIsExpandedChanged(isExpanded);

        if (isExpanded)
        {
            if (this is not IProjectRootWithFile) Icon = DefaultFolderOpenIconModel;
            _ = LoadContentAsync(false);
        }
        else
        {
            if (this is not IProjectRootWithFile) Icon = DefaultFolderClosedIconModel;

            CancelLoad();

            Children?.Clear();

            // The full path is not known yet while a root is constructed
            if (Directory.Exists(FullPath))
                SetLoadingDummy(HiddenFiles.Enumerate(FullPath, Root.ShowHiddenFiles).Any());
        }
    }

    public async Task RefreshAsync(bool recursive = false)
    {
        var isLoaded = IsExpanded || (Children?.Count > 0 && Children.All(x => x is IProjectEntry));

        if (isLoaded)
            await LoadContentAsync(false);
        else
            await RefreshLoadingDummyAsync();

        if (!recursive || Children == null) return;

        foreach (var folder in Children.OfType<IProjectFolder>().ToArray())
            await folder.RefreshAsync(true);
    }

    /// <summary>
    ///     Loads the direct children from disk and merges them into <see cref="ProjectEntry.Children" />.
    /// </summary>
    /// <param name="removeExcluded">
    ///     Also removes loaded entries that are not included in the project (anymore). Otherwise only entries that
    ///     are gone or hidden are removed, so a folder that was just created does not disappear until it has files.
    /// </param>
    protected async Task LoadContentAsync(bool removeExcluded = true)
    {
        var cancellationToken = StartLoad();
        _removeExcluded |= removeExcluded;

        try
        {
            var fullPath = FullPath;

            if (!Directory.Exists(fullPath))
            {
                LoadingFailed = true;
                return;
            }

            LoadingFailed = false;

            var root = Root;
            var showHidden = root.ShowHiddenFiles;
            var entries = await Task.Run(() => ReadEntries(root, fullPath, showHidden), cancellationToken);
            if (cancellationToken.IsCancellationRequested) return;

            Children ??= [];

            var onDisk = entries.ToDictionary(x => x.Name);
            for (var i = Children.Count - 1; i >= 0; i--)
                if (Children[i] is not IProjectEntry child ||
                    !onDisk.TryGetValue(child.Name, out var entry) ||
                    entry.IsDirectory != child is IProjectFolder ||
                    (_removeExcluded && !entry.IsIncluded))
                    Children.RemoveAt(i);
                else if (child is IProjectFile)
                    child.LoadingFailed = false;

            _removeExcluded = false;

            var loaded = Children.Select(x => x.Header).ToHashSet();
            var added = 0;

            foreach (var entry in entries)
            {
                if (!entry.IsIncluded || !loaded.Add(entry.Name)) continue;

                IProjectEntry child = entry.IsDirectory
                    ? ConstructNewProjectFolder(entry.Name, this)
                    : ConstructNewProjectFile(entry.Name, this);
                SetIsHidden(child, entry.IsHidden);
                Insert(child);

                // Keep the UI responsive in large folders
                if (++added % 100 != 0) continue;
                await Task.Delay(1, cancellationToken);
                loaded.UnionWith(Children.Select(x => x.Header));
            }
        }
        catch (OperationCanceledException)
        {
            // Collapsed or overtaken by a newer load
        }
        catch (Exception e)
        {
            ContainerLocator.Container.Resolve<ILogger>()?.Error($"Could not load {Header}: {e.Message}", e);
        }
    }

    private async Task RefreshLoadingDummyAsync()
    {
        var cancellationToken = StartLoad();
        var fullPath = FullPath;
        var root = Root;
        var showHidden = root.ShowHiddenFiles;

        try
        {
            var hasContent = await Task.Run(
                () => HiddenFiles.Enumerate(fullPath, showHidden).Any(x => IsIncluded(root, x, showHidden)),
                cancellationToken);
            if (!cancellationToken.IsCancellationRequested) SetLoadingDummy(hasContent);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            ContainerLocator.Container.Resolve<ILogger>()?.Error($"Could not load {Header}: {e.Message}", e);
        }
    }

    /// <summary>
    ///     A collapsed folder only has a placeholder, so it can be expanded.
    /// </summary>
    private void SetLoadingDummy(bool hasContent)
    {
        Children ??= [];

        if (hasContent && Children.Count == 0) Children.Add(new LoadingDummyNode());
        else if (!hasContent && Children is [LoadingDummyNode]) Children.Clear();
    }

    private static List<(string Name, bool IsDirectory, bool IsHidden, bool IsIncluded)> ReadEntries(IProjectRoot root,
        string directory, bool showHidden)
    {
        return HiddenFiles.Enumerate(directory, showHidden)
            .Select(x => (Name: Path.GetFileName(x.FullPath), x.IsDirectory, x.IsHidden,
                IsIncluded: IsIncluded(root, x, showHidden)))
            .OrderBy(x => x.IsDirectory ? 0 : 1)
            .ThenBy(x => x.Name, ExplorerNameComparer)
            .ToList();
    }

    private static bool IsIncluded(IProjectRoot root, HiddenFileEntry entry, bool showHidden)
    {
        return entry.IsDirectory
            ? ContainsIncludedFiles(root, entry.FullPath, showHidden)
            : root.IsPathIncluded(Path.GetRelativePath(root.RootFolderPath, entry.FullPath));
    }

    private CancellationToken StartLoad()
    {
        CancelLoad();
        _loadCancellation = new CancellationTokenSource();
        return _loadCancellation.Token;
    }

    private void CancelLoad()
    {
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _loadCancellation = null;
    }
}
