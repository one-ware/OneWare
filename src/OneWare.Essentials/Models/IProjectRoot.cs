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
    ///     When true, the explorer shows every file on disk below the root instead of only the
    ///     files that belong to the project. This only affects visibility, not project membership.
    /// </summary>
    public bool ShowAllFiles
    {
        get => false;
        set { }
    }

    /// <summary>
    ///     Returns true if the path (relative to <see cref="RootFolderPath" />) should be shown in the explorer.
    /// </summary>
    public bool IsPathVisible(string path)
    {
        return ShowAllFiles || IsPathIncluded(path);
    }
}
