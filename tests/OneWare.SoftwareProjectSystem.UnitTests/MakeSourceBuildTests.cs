using CommunityToolkit.Mvvm.Input;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;
using OneWare.SoftwareProjectSystem.Services;
using System.Reflection;
using Xunit;

namespace OneWare.SoftwareProjectSystem.UnitTests;

public sealed class MakeSourceBuildTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("oneware-make-source-").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    [Theory]
    [InlineData("main.c", true)]
    [InlineData("main.s", true)]
    [InlineData("main.S", true)]
    [InlineData("main.sx", true)]
    [InlineData("main.cpp", false)]
    [InlineData("main.C", false)]
    [InlineData("main.asm", false)]
    [InlineData("Makefile", false)]
    public void SourceFileTypes(string name, bool expected)
        => Assert.Equal(expected, MakeSourceBuildResolver.IsSupportedSource(name));

    [Fact]
    public void FindsNearestMakefileAndPreservesRelativePath()
    {
        var src = Directory.CreateDirectory(Path.Combine(_root, "src", "nested")).FullName;
        var file = Path.Combine(src, "my app's.c");
        File.WriteAllText(file, "");
        var rootMakefile = Path.Combine(_root, "Makefile");
        File.WriteAllText(rootMakefile, "");
        var rootResult = MakeSourceBuildResolver.Resolve(_root, file)!;
        Assert.Equal(rootMakefile, rootResult.MakefilePath);
        Assert.Equal("src/nested/my app's.hex", rootResult.Target);

        var parentMakefile = Path.Combine(_root, "src", "makefile");
        File.WriteAllText(parentMakefile, "");
        var parentResult = MakeSourceBuildResolver.Resolve(_root, file)!;
        Assert.Equal(parentMakefile, parentResult.MakefilePath);
        Assert.Equal("nested/my app's.hex", parentResult.Target);

        var nearest = Path.Combine(src, "Makefile");
        File.WriteAllText(nearest, "");
        var nearestResult = MakeSourceBuildResolver.Resolve(_root, file)!;
        Assert.Equal(nearest, nearestResult.MakefilePath);
        Assert.Equal("my app's.hex", nearestResult.Target);
    }

    [Fact]
    public void PrefersGnuMakefileInTheSameDirectory()
    {
        var source = Path.Combine(_root, "main.S");
        File.WriteAllText(source, "");
        File.WriteAllText(Path.Combine(_root, "Makefile"), "");
        File.WriteAllText(Path.Combine(_root, "GNUmakefile"), "");
        var result = MakeSourceBuildResolver.Resolve(_root, source)!;
        Assert.Equal(Path.Combine(_root, "GNUmakefile"), result.MakefilePath);
        Assert.Equal("main.hex", result.Target);
    }

    [Fact]
    public void PrefersLowercaseMakefileWhenBothNamesExist()
    {
        if (OperatingSystem.IsWindows()) return;
        var source = Path.Combine(_root, "main.c");
        File.WriteAllText(source, "");
        File.WriteAllText(Path.Combine(_root, "Makefile"), "");
        File.WriteAllText(Path.Combine(_root, "makefile"), "");
        Assert.Equal(Path.Combine(_root, "makefile"), MakeSourceBuildResolver.Resolve(_root, source)!.MakefilePath);
    }

    [Fact]
    public void StopsAtProjectRootAndRejectsMissingOrOutsideSources()
    {
        var project = Directory.CreateDirectory(Path.Combine(_root, "project")).FullName;
        var source = Path.Combine(project, "main.c");
        File.WriteAllText(source, "");
        File.WriteAllText(Path.Combine(_root, "Makefile"), "");
        Assert.Null(MakeSourceBuildResolver.Resolve(project, source));
        Assert.Throws<ArgumentException>(() => MakeSourceBuildResolver.Resolve(project, Path.Combine(_root, "other.c")));
        Assert.Throws<FileNotFoundException>(() => MakeSourceBuildResolver.Resolve(project, Path.Combine(project, "missing.c")));
    }

    [AvaloniaFact]
    public async Task MenuRunsPatternRuleTargetAndReportsFailures()
    {
        var sourceDir = Directory.CreateDirectory(Path.Combine(_root, "src")).FullName;
        var source = Path.Combine(sourceDir, "firmware.c");
        await File.WriteAllTextAsync(source, "");
        await File.WriteAllTextAsync(Path.Combine(_root, "Makefile"), "%.hex: %.c\n");

        var explorer = DispatchProxy.Create<IProjectExplorerService, MakeIntegrationTests.TestExplorer>();
        var terminal = DispatchProxy.Create<ITerminalManagerService, MakeIntegrationTests.TestTerminal>();
        var terminalProxy = (MakeIntegrationTests.TestTerminal)(object)terminal;
        var root = DispatchProxy.Create<IProjectRoot, TestRoot>();
        ((TestRoot)(object)root).Directory = _root;
        var file = DispatchProxy.Create<IProjectFile, MakeIntegrationTests.TestFile>();
        var fileProxy = (MakeIntegrationTests.TestFile)(object)file;
        fileProxy.Path = source;
        fileProxy.Root = root;
        var logger = new RecordingLogger();
        using var services = new ServiceCollection().AddSingleton(terminal).BuildServiceProvider();
        var menus = new MakeExplorerContextMenu(explorer, new MakeExecutionService(services), logger);
        var items = new List<MenuItemModel>();
        menus.Construct([file], items);
        var command = Assert.IsAssignableFrom<IAsyncRelayCommand>(Assert.Single(items).Command);

        await command.ExecuteAsync(null);
        Assert.Contains("src/firmware.hex", terminalProxy.Command);
        Assert.Equal(_root, terminalProxy.WorkingDirectory);

        terminalProxy.Command = "";
        ((MakeIntegrationTests.TestExplorer)(object)explorer).SaveSucceeds = false;
        await command.ExecuteAsync(null);
        Assert.Empty(terminalProxy.Command);
        Assert.Contains(logger.Messages, x => x.Contains("could not be saved"));

        ((MakeIntegrationTests.TestExplorer)(object)explorer).SaveSucceeds = true;
        terminalProxy.ExitCode = 2;
        await command.ExecuteAsync(null);
        Assert.Contains(logger.Messages, x => x.Contains("exit code 2"));

        terminalProxy.TimedOut = true;
        await command.ExecuteAsync(null);
        Assert.Contains(logger.Messages, x => x.Contains("timed out"));

        File.Delete(Path.Combine(_root, "Makefile"));
        terminalProxy.Command = "";
        await command.ExecuteAsync(null);
        Assert.Empty(terminalProxy.Command);
        Assert.Contains(logger.Messages, x => x.Contains("No Makefile found"));
    }

    [AvaloniaFact]
    public void SourceMenuIsNotAddedForUnsupportedOrMultipleFiles()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var explorer = DispatchProxy.Create<IProjectExplorerService, MakeIntegrationTests.TestExplorer>();
        var menus = new MakeExplorerContextMenu(explorer, new MakeExecutionService(services), new RecordingLogger());
        var file = DispatchProxy.Create<IProjectFile, MakeIntegrationTests.TestFile>();
        var fileProxy = (MakeIntegrationTests.TestFile)(object)file;
        var items = new List<MenuItemModel>();
        fileProxy.Path = Path.Combine(_root, "main.cpp");
        menus.Construct([file], items);
        Assert.Empty(items);
        fileProxy.Path = Path.Combine(_root, "main.c");
        menus.Construct([file, file], items);
        Assert.Empty(items);
        menus.Construct([file], items);
        Assert.Equal("Build .hex", Assert.Single(items).Header);
    }

    public class TestRoot : DispatchProxy
    {
        public string Directory { get; set; } = "";

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.Name == "get_RootFolderPath" ? Directory : throw new NotSupportedException(targetMethod?.Name);
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }
}
