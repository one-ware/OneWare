namespace OneWare.Essentials.Models;

public interface IProjectFolder : IProjectEntry
{
    public void Add(IProjectEntry entry);

    public void Remove(IProjectEntry entry);

    public void SetIsExpanded(bool newValue);

    public IProjectFile AddFile(string relativePath, bool createNew = false);

    public IProjectFolder AddFolder(string relativePath, bool createNew = false);

    public IProjectEntry? GetLoadedEntry(string relativePath);
    
    public IProjectEntry? GetEntry(string? relativePath);
    
    public IProjectFile? GetFile(string? relativePath);
    
    public IProjectFolder? GetFolder(string? relativePath);
    
    /// <summary>
    /// Returns the relative paths of files (included in the project) for this folder. Hidden files are left out,
    /// no matter if the explorer shows them, so tools always get the same files.
    /// </summary>
    public IEnumerable<string> GetFiles(string searchPattern = "*", bool recursive = true);

    /// <summary>
    /// Same as <see cref="GetFiles(string, bool)" />, optionally with hidden files. Use
    /// <see cref="IProjectRoot.ShowHiddenFiles" /> to get what the user sees in the explorer.
    /// </summary>
    public IEnumerable<string> GetFiles(string searchPattern, bool recursive, bool includeHidden) =>
        GetFiles(searchPattern, recursive);
    
    /// <summary>
    /// Returns the relative paths of directories (included in the project) for this folder
    /// </summary>
    public IEnumerable<string> GetDirectories(string searchPattern = "*", bool recursive = true);

    /// <summary>
    /// Updates the loaded part of the tree from disk. Entries that still exist stay the same objects, so expanded
    /// folders and the selection are kept. Has to be called on the UI thread.
    /// </summary>
    public Task RefreshAsync(bool recursive = false) => Task.CompletedTask;
}