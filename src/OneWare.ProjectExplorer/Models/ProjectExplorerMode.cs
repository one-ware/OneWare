namespace OneWare.ProjectExplorer.Models;

public enum ProjectExplorerMode
{
    /// <summary>Only files that belong to the project are shown.</summary>
    Projects = 0,

    /// <summary>All files on disk below the project roots are shown.</summary>
    Files = 1
}
