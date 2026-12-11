using OneWare.SoftwareProjectSystem.Build;

namespace OneWare.SoftwareProjectSystem.Services;

internal sealed record MakeSourceBuild(string MakefilePath, string Target);

internal static class MakeSourceBuildResolver
{
    private static readonly string[] MakefileNames = ["GNUmakefile", "makefile", "Makefile"];

    internal static bool IsSupportedSource(string path)
    {
        var extension = Path.GetExtension(path);
        return SimpleBuildSystem.CExtensions.Contains(extension, StringComparer.Ordinal) ||
               SimpleBuildSystem.AsmExtensions.Contains(extension, StringComparer.Ordinal);
    }

    internal static MakeSourceBuild? Resolve(string projectDirectory, string sourcePath)
    {
        var root = Path.GetFullPath(projectDirectory);
        var source = Path.GetFullPath(sourcePath);
        var relativeToRoot = Path.GetRelativePath(root, source);
        if (Path.IsPathRooted(relativeToRoot) || relativeToRoot == ".." ||
            relativeToRoot.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("The source file is outside the project directory.");

        if ((File.GetAttributes(source) & FileAttributes.Directory) != 0)
            throw new IOException($"The source path is not a file: {source}");

        var directory = Path.GetDirectoryName(source) ?? throw new ArgumentException("Invalid source path.");
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        while (true)
        {
            var filenames = Directory.EnumerateFiles(directory)
                .Select(Path.GetFileName)
                .Where(name => name is "GNUmakefile" or "makefile" or "Makefile")
                .ToHashSet(StringComparer.Ordinal);
            foreach (var name in MakefileNames)
            {
                if (!filenames.Contains(name)) continue;
                var makefile = Path.Combine(directory, name);
                var target = Path.ChangeExtension(Path.GetRelativePath(directory, source), ".hex")
                    .Replace(Path.DirectorySeparatorChar, '/');
                return new MakeSourceBuild(makefile, target);
            }

            if (string.Equals(Path.TrimEndingDirectorySeparator(directory), Path.TrimEndingDirectorySeparator(root),
                    comparison))
                return null;

            directory = Path.GetDirectoryName(directory)
                        ?? throw new IOException($"Could not find project directory '{root}' while looking for a Makefile.");
        }
    }
}
