namespace OneWare.Essentials.Models;

public interface IProjectRoot : IProjectFolder
{
    public string ProjectTypeId { get; }
    public string ProjectPath { get; }
    public string RootFolderPath { get; }
    public bool IsActive { get; set; }
    public bool IsPathIncluded(string path);
    public void IncludePath(string path);

    /// <summary>
    ///     True if nothing inside this folder (relative path) can be included, so it doesn't need to be searched
    /// </summary>
    public bool IsDirectoryExcluded(string relativePath) => false;

    /// <summary>
    ///     Shows hidden files and folders in the tree. Call <see cref="IProjectFolder.RefreshAsync" /> to apply a change.
    /// </summary>
    public bool ShowHiddenFiles
    {
        get => true;
        set { }
    }
}
