namespace OneWare.Core.ViewModels.Windows;

public record BreadcrumbItem(string Name, bool IsFirst)
{
    /// <summary>
    ///     Splits a file path into the project folder and everything below it.
    ///     Files outside of the projects are shown by name only.
    /// </summary>
    public static IReadOnlyList<BreadcrumbItem> Create(string? filePath, IEnumerable<string> projectFolders)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return [];

        // The innermost project wins when projects are nested
        var match = projectFolders
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => (Folder: x, Relative: Path.GetRelativePath(x, filePath)))
            .Where(x => !Path.IsPathRooted(x.Relative) && x.Relative != "." && x.Relative.Split('/', '\\')[0] != "..")
            .OrderBy(x => x.Relative.Length)
            .FirstOrDefault();

        string[] names = match.Folder == null
            ? [Path.GetFileName(filePath)]
            :
            [
                Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(match.Folder))),
                .. match.Relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            ];

        return names.Select((x, i) => new BreadcrumbItem(x, i == 0)).ToArray();
    }
}
