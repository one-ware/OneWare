using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using DynamicData;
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

    private bool _isLoading;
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

            if (!Root.IsPathVisible(FullPath))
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

            var created = AddFolder(folderName, createNew);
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

        //Insert in correct posiion
        var inserted = false;
        for (var i = 0; i < Children.Count; i++)
        {
            if (Children[i] is IProjectEntry && ((entry is ProjectFolder && Children[i] is not ProjectFolder) ||
                                                 (entry is ProjectFolder && Children[i] is ProjectFolder &&
                                                  ExplorerNameComparer.Compare(entry.Header, Children[i].Header) <=
                                                  0) ||
                                                 //Insert if both are folders
                                                 (entry is not ProjectFolder && Children[i] is not ProjectFolder &&
                                                  ExplorerNameComparer.Compare(entry.Header, Children[i].Header) <= 0)))
                //Insert if both are files
            {
                Children.Insert(i, entry);
                inserted = true;
                break;
            }
        }

        if (!inserted) Children.Add(entry);
        entry.TopFolder = this;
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

        if (!Root.IsPathIncluded(Path.Combine(RelativePath, relativePath)))
            return null;

        var visual = SearchEntries(relativePath);
        if (visual != null) return visual;

        // Create it in the visual tree and return it.
        var fullPath = Path.Combine(FullPath, relativePath);
        if (!File.Exists(fullPath)) return null;

        var fileInfo = new FileInfo(fullPath);

        if (fileInfo.Attributes.HasFlag(FileAttributes.Directory))
        {
            return AddFolder(relativePath);
        }
        else
        {
            return AddFile(relativePath);
        }
    }

    public virtual IProjectFile? GetFile(string? relativePath)
    {
        return GetEntry(relativePath) as IProjectFile;
    }

    public virtual IProjectFile? GetFolder(string? relativePath)
    {
        return GetEntry(relativePath) as IProjectFile;
    }

    public virtual IEnumerable<string> GetFiles(string searchPattern = "*", bool recursive = true)
    {
        var path = FullPath;

        var options = new EnumerationOptions
        {
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
            IgnoreInaccessible = true,
            RecurseSubdirectories = recursive,
        };

        foreach (var file in Directory.EnumerateFiles(path, searchPattern, options))
        {
            var relativeToRoot = Path.GetRelativePath(Root.RootFolderPath, file);
            if (Root.IsPathIncluded(relativeToRoot)) yield return Path.GetRelativePath(FullPath, file);
        }
    }

    public IEnumerable<string> GetDirectories(string searchPattern = "*", bool recursive = true)
    {
        var path = FullPath;

        var options = new EnumerationOptions
        {
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
            IgnoreInaccessible = true,
            RecurseSubdirectories = recursive,
        };

        foreach (var directory in Directory.EnumerateDirectories(path, searchPattern, options))
        {
            // Check if there is any included file
            if (!Root.IsPathIncluded(directory) && !Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                    .Any(x => Root.IsPathIncluded(Path.GetRelativePath(Root.RootFolderPath, x)))) continue;

            yield return Path.GetRelativePath(FullPath, directory);
        }
    }

    /// <summary>
    ///     Directories shown in the explorer (full paths, non recursive). Respects <see cref="IProjectRoot.ShowAllFiles" />.
    /// </summary>
    protected IEnumerable<string> GetVisibleDirectoryPaths()
    {
        if (!Root.ShowAllFiles)
            return GetDirectories("*", false).Select(x => Path.Combine(FullPath, x));

        return Directory.EnumerateDirectories(FullPath, "*", VisibleEnumerationOptions);
    }

    /// <summary>
    ///     Files shown in the explorer (full paths, non recursive). Respects <see cref="IProjectRoot.ShowAllFiles" />.
    /// </summary>
    protected IEnumerable<string> GetVisibleFilePaths()
    {
        if (!Root.ShowAllFiles)
            return GetFiles("*", false).Select(x => Path.Combine(FullPath, x));

        return Directory.EnumerateFiles(FullPath, "*", VisibleEnumerationOptions);
    }

    private static EnumerationOptions VisibleEnumerationOptions => new()
    {
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        IgnoreInaccessible = true,
        RecurseSubdirectories = false
    };

    /// <summary>
    ///     Reconciles the loaded children with the currently visible entries on disk without
    ///     collapsing expanded folders.
    /// </summary>
    protected async Task RefreshVisibleChildrenAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) return;

        // Collapsed, not yet loaded folders only hold a placeholder; roots are preloaded and need reconciling
        if (!IsExpanded && Children?.Any(x => x is LoadingDummyNode) == true) return;

        if (_isLoading)
        {
            await LoadContentAsync();
            return;
        }

        if (!Directory.Exists(FullPath)) return;

        HashSet<string> folderNames;
        HashSet<string> fileNames;
        try
        {
            folderNames = GetVisibleDirectoryPaths().Select(x => Path.GetFileName(x))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            fileNames = GetVisibleFilePaths().Select(x => Path.GetFileName(x))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e)
        {
            ContainerLocator.Container.Resolve<ILogger>()?.Error(e.Message, e);
            return;
        }

        Children ??= [];

        foreach (var child in Children.OfType<IProjectEntry>().ToList())
        {
            var visible = child is IProjectFolder
                ? folderNames.Remove(child.Name)
                : fileNames.Remove(child.Name);

            // Keep entries for missing files (LoadingFailed) like before
            if (!visible && !child.LoadingFailed) Children.Remove(child);
        }

        foreach (var name in folderNames) Insert(ConstructNewProjectFolder(name, this));
        foreach (var name in fileNames) Insert(ConstructNewProjectFile(name, this));

        foreach (var folder in Children.OfType<ProjectFolder>().ToList())
        {
            if (cancellationToken.IsCancellationRequested) return;
            await folder.RefreshVisibleChildrenAsync(cancellationToken);
        }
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
            _ = LoadContentAsync();
        }
        else
        {
            if (this is not IProjectRootWithFile) Icon = DefaultFolderClosedIconModel;

            CancelLoad();

            Children?.Clear();

            if (Directory.Exists(FullPath) &&
                Directory.EnumerateFileSystemEntries(FullPath).Any())
            {
                if (Children == null) Children = new ObservableCollection<IProjectExplorerNode>();
                Children.Add(new LoadingDummyNode());
            }
        }
    }

    protected async Task LoadContentAsync()
    {
        CancelLoad();
        _loadCancellation = new CancellationTokenSource();
        var cancellationToken = _loadCancellation.Token;
        _isLoading = true;

        try
        {
            await LoadContentCoreAsync(cancellationToken);
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested) _isLoading = false;
        }
    }

    private async Task LoadContentCoreAsync(CancellationToken cancellationToken)
    {
        if (Children?.Count > 0)
        {
            Children.Clear();
        }

        if (!Directory.Exists(FullPath))
        {
            LoadingFailed = true;
            return;
        }

        LoadingFailed = false;

        // Batch size (tweakable)
        const int batchSize = 50;

        Children ??= [];

        // Load folders first
        await foreach (var folder in EnumerateFoldersAsync(batchSize, cancellationToken))
        {
            if (cancellationToken.IsCancellationRequested) break;
            Children.Add(folder);
        }

        // Load files after
        await foreach (var file in EnumerateFilesAsync(batchSize, cancellationToken))
        {
            if (cancellationToken.IsCancellationRequested) break;
            Children.Add(file);
        }

        if (!cancellationToken.IsCancellationRequested)
            SortChildren();
    }

    private async IAsyncEnumerable<IProjectFolder> EnumerateFoldersAsync(int batchSize,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var matches = GetVisibleDirectoryPaths();

        int count = 0;

        foreach (var match in matches)
        {
            if (cancellationToken.IsCancellationRequested) yield break;
            yield return ConstructNewProjectFolder(Path.GetFileName(match), this);

            count++;

            // Yield control back to UI every batch
            if (count % batchSize == 0)
            {
                await Task.Yield();
                await Task.Delay(10, cancellationToken);
            }
        }
    }

    private async IAsyncEnumerable<IProjectFile> EnumerateFilesAsync(int batchSize,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var matches = GetVisibleFilePaths();

        int count = 0;

        foreach (var match in matches)
        {
            if (cancellationToken.IsCancellationRequested) yield break;
            yield return ConstructNewProjectFile(Path.GetFileName(match), this);

            count++;

            if (count % batchSize == 0)
            {
                await Task.Yield();
                await Task.Delay(10, cancellationToken);
            }
        }
    }


    private void CancelLoad()
    {
        _isLoading = false;
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _loadCancellation = null;
    }

    private void SortChildren()
    {
        if (Children == null) return;

        var ordered = Children
            .OfType<IProjectEntry>()
            .OrderBy(entry => entry is ProjectFolder ? 0 : 1)
            .ThenBy(entry => entry.Header, ExplorerNameComparer)
            .ToList();

        if (ordered.Count == 0) return;

        Children.Clear();
        Children.AddRange(ordered);
    }
}