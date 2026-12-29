using System.IO.Enumeration;

namespace OneWare.Essentials.Helpers;

/// <summary>
///     Decides which files and folders of a project are hidden. The rules are the same on every platform: names that
///     start with a dot are hidden, and so is everything the file system marks as hidden or system.
/// </summary>
public static class HiddenFiles
{
    // Nobody edits these by hand, and version control folders are large and change all the time
    private static readonly HashSet<string> IgnoredNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".svn", ".hg", ".DS_Store", "Thumbs.db", "desktop.ini"
    };

    /// <summary>
    ///     True for version control data and files the operating system creates. They are never shown, even if hidden
    ///     files are.
    /// </summary>
    public static bool IsIgnored(string name)
    {
        return IgnoredNames.Contains(name);
    }

    /// <summary>
    ///     True if any part of the path is ignored, see <see cref="IsIgnored" />.
    /// </summary>
    public static bool IsIgnoredPath(string relativePath)
    {
        return relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(IsIgnored);
    }

    public static bool IsHidden(string name, FileAttributes attributes)
    {
        return name.StartsWith('.') || (attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0;
    }

    /// <summary>
    ///     Checks a single file or folder on disk. Hidden parent folders are not taken into account.
    /// </summary>
    public static bool IsHidden(string fullPath)
    {
        var name = Path.GetFileName(fullPath);
        try
        {
            return IsHidden(name, File.GetAttributes(fullPath));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return IsHidden(name, default);
        }
    }

    /// <summary>
    ///     Lists files and folders without ignored entries. Folders that can't be read are skipped.
    /// </summary>
    /// <param name="shouldRecurse">Gets the full path of a folder and decides if its content is listed too.</param>
    public static IEnumerable<HiddenFileEntry> Enumerate(string directory, bool includeHidden,
        Func<string, bool>? shouldRecurse = null)
    {
        if (!Directory.Exists(directory)) return [];

        return new FileSystemEnumerable<HiddenFileEntry>(directory,
            (ref FileSystemEntry entry) => new HiddenFileEntry(entry.ToFullPath(), entry.IsDirectory, IsHidden(ref entry)),
            new EnumerationOptions
            {
                AttributesToSkip = 0,
                IgnoreInaccessible = true,
                RecurseSubdirectories = shouldRecurse != null
            })
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) => IsVisible(ref entry),
            ShouldRecursePredicate = (ref FileSystemEntry entry) =>
                IsVisible(ref entry) && shouldRecurse!(entry.ToFullPath())
        };

        bool IsVisible(ref FileSystemEntry entry)
        {
            return !IsIgnored(entry.FileName.ToString()) && (includeHidden || !IsHidden(ref entry));
        }

        static bool IsHidden(ref FileSystemEntry entry)
        {
            return HiddenFiles.IsHidden(entry.FileName.ToString(), entry.Attributes);
        }
    }
}

public readonly record struct HiddenFileEntry(string FullPath, bool IsDirectory, bool IsHidden);
