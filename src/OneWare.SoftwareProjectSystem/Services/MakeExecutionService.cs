using OneWare.Essentials.Services;

namespace OneWare.SoftwareProjectSystem.Services;

public sealed record MakeExecutionResult(bool Success, string Output, string? Message);

public class MakeExecutionService(IServiceProvider serviceProvider)
{
    internal static string ResolveProjectPath(string projectDirectory, string path)
    {
        if (Path.IsPathRooted(path))
            throw new ArgumentException("Makefile and artifact paths must be relative to the project root.");
        return Path.GetFullPath(path, projectDirectory);
    }

    public async Task<MakeExecutionResult> ExecuteAsync(string makefile, string? target, string title,
        CancellationToken cancellationToken = default)
    {
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(makefile);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new(false, "", $"Invalid Makefile path: {e.Message}");
        }

        if (!File.Exists(fullPath))
            return new(false, "", $"Makefile not found: {fullPath}");
        if (!serviceProvider.IsRegistered<ITerminalManagerService>())
            return new(false, "", "Make requires the integrated terminal, which is not available.");

        string command;
        try
        {
            command = BuildCommand(Path.GetFileName(fullPath), target, OperatingSystem.IsWindows());
        }
        catch (ArgumentException e)
        {
            return new(false, "", e.Message);
        }

        var terminal = serviceProvider.Resolve<ITerminalManagerService>();
        var result = await terminal.ExecuteInTerminalAsync(command, $"make-{fullPath}", title,
            Path.GetDirectoryName(fullPath), true, null, null, cancellationToken);
        if (cancellationToken.IsCancellationRequested)
            return new(false, result.Output, "Make was cancelled.");
        if (result.TimedOut)
            return new(false, result.Output, "Make timed out or the terminal could not be started.");
        if (result.ExitCode != 0)
            return new(false, result.Output, $"Make failed with exit code {result.ExitCode}.");
        return new(true, result.Output, null);
    }

    internal static string BuildCommand(string makefile, string? target, bool windows)
    {
        ValidateArgument(makefile, "Makefile");
        if (!string.IsNullOrEmpty(target))
        {
            ValidateArgument(target, "Target");
            if (target.Contains('='))
                throw new ArgumentException("Make targets containing '=' cannot be passed as a target.");
        }

        static string Quote(string value, bool windows) => windows
            ? "'" + value.Replace("'", "''") + "'"
            : "'" + value.Replace("'", "'\\''") + "'";

        var command = $"make --file {Quote(makefile, windows)}";
        if (!string.IsNullOrEmpty(target)) command += $" -- {Quote(target, windows)}";
        return command;
    }

    private static void ValidateArgument(string argument, string name)
    {
        if (string.IsNullOrWhiteSpace(argument) || argument.Any(char.IsControl))
            throw new ArgumentException($"{name} contains invalid characters.");
    }
}
