using System.Threading;
using Avalonia.Layout;
using Avalonia.Media;
using OneWare.Essentials.Models;

namespace OneWare.ProjectSystem.Models;

public abstract class ProjectRoot : ProjectFolder, IProjectRoot
{
    protected ProjectRoot(string rootFolderPath) : base(Path.GetFileName(rootFolderPath),
        null)
    {
        RootFolderPath = rootFolderPath;
        TopFolder = this;
    }

    public abstract string ProjectPath { get; }

    public abstract string ProjectTypeId { get; }
    public string RootFolderPath { get; }
    public override string FullPath => RootFolderPath;

    public bool IsActive
    {
        get;
        set
        {
            SetProperty(ref field, value);
            FontWeight = value ? FontWeight.Bold : FontWeight.Regular;
        }
    }

    private CancellationTokenSource? _visibilityRefreshCancellation;

    public bool ShowAllFiles
    {
        get;
        set
        {
            if (!SetProperty(ref field, value)) return;
            _ = RefreshVisibilityAsync();
        }
    }

    public Task InitializeAsync()
    {
        return LoadContentAsync();
    }

    public bool IsPathVisible(string path)
    {
        if (IsPathIncluded(path)) return true;
        if (!ShowAllFiles) return false;

        // Like the explorer enumeration, skip hidden/system entries and everything below them
        var current = Path.GetRelativePath(RootFolderPath, Path.Combine(RootFolderPath, path));
        if (current == ".") return true;
        if (current.StartsWith("..") || Path.IsPathRooted(current)) return false;

        while (!string.IsNullOrEmpty(current))
        {
            try
            {
                var attributes = File.GetAttributes(Path.Combine(RootFolderPath, current));
                if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) return false;
            }
            catch
            {
                return false;
            }

            current = Path.GetDirectoryName(current);
        }

        return true;
    }

    /// <summary>
    ///     Updates the loaded tree after <see cref="ShowAllFiles" /> changed while keeping expanded folders expanded.
    /// </summary>
    public Task RefreshVisibilityAsync()
    {
        _visibilityRefreshCancellation?.Cancel();
        _visibilityRefreshCancellation?.Dispose();
        _visibilityRefreshCancellation = new CancellationTokenSource();
        return RefreshVisibleChildrenAsync(_visibilityRefreshCancellation.Token);
    }

    public abstract bool IsPathIncluded(string path);

    public abstract void IncludePath(string path);
}