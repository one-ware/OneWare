using System.Reflection;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OneWare.Essentials.Models;
using OneWare.Essentials.ProjectActions;
using OneWare.Essentials.Services;
using OneWare.SoftwareProjectSystem.Models;
using OneWare.SoftwareProjectSystem.Services;
using Xunit;

namespace OneWare.SoftwareProjectSystem.UnitTests;

public sealed class MakeIntegrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "oneware-make-" + Guid.NewGuid().ToString("N"));

    public MakeIntegrationTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    [Fact]
    public void DiscoversExplicitTargetsWithoutEvaluatingMake()
    {
        var source = """
            # comment: fake
            CC := gcc
            A += more
            define macro
            hidden:
            endef
            include extra.mk
            .PHONY: all clean $(GENERATED) $(addprefix foo, bar) other
            all app: main.c
            RECIPE
            clean::
            %.o: %.c
            generated$(suffix): foo
            $(foreach x,a b,$(x)): foo
            escaped\ target: dep # comment
            ifeq ($(MODE),debug)
            debug: all
            endif
            .SUFFIXES:
            """.Replace("RECIPE", "\techo ignored: recipe");

        Assert.Equal(["all", "clean", "other", "app", "escaped target", "debug"], MakeTargetParser.Parse(source));
    }

    [Fact]
    public void DiscoversContinuedAndGroupedRules()
    {
        Assert.Equal(["one", "two", "three", "four"],
            MakeTargetParser.Parse("one \\\n two: x\nthree four &: y\n"));
    }

    [Theory]
    [InlineData(true, "make --file 'my file''s.mk' -- 'a''b; echo bad'")]
    [InlineData(false, "make --file 'my file'\\''s.mk' -- 'a'\\''b; echo bad'")]
    public void QuotesMakeArgumentsForTheShell(bool windows, string expected)
    {
        Assert.Equal(expected, MakeExecutionService.BuildCommand("my file's.mk", "a'b; echo bad", windows));
        Assert.Equal("make --file 'Makefile'", MakeExecutionService.BuildCommand("Makefile", null, windows));
        Assert.Throws<ArgumentException>(() => MakeExecutionService.BuildCommand("Makefile", "FOO=bar", windows));
        Assert.Throws<ArgumentException>(() => MakeExecutionService.BuildCommand("Makefile", "a\nb", windows));
    }

    [AvaloniaFact]
    public async Task MakeSettingsRoundTrip()
    {
        var file = Path.Combine(_root, "test.swproj");
        var root = new SoftwareProjectRoot(file)
        {
            BuildSystem = SoftwareProjectRoot.BuildSystemMake,
            MakefilePath = "firmware/Makefile",
            MakeBuildTarget = "all",
            MakeCleanTarget = "clean",
            MakeArtifactPath = "firmware/out.elf",
            MakeArtifactType = SoftwareProjectRoot.MakeArtifactElf
        };
        Assert.True(await root.SaveAsync());
        var loaded = new SoftwareProjectRoot(file);
        Assert.True(await loaded.LoadAsync());
        Assert.True(loaded.UsesMake);
        Assert.Equal("firmware/Makefile", loaded.MakefilePath);
        Assert.Equal("all", loaded.MakeBuildTarget);
        Assert.Equal("clean", loaded.MakeCleanTarget);
        Assert.Equal("firmware/out.elf", loaded.MakeArtifactPath);
        Assert.Equal(SoftwareProjectRoot.MakeArtifactElf, loaded.MakeArtifactType);

        var old = new SoftwareProjectRoot(Path.Combine(_root, "old.swproj"));
        Assert.Equal(SoftwareProjectRoot.BuildSystemSimple, old.BuildSystem);
        Assert.Equal("Makefile", old.MakefilePath);
        Assert.Null(old.MakeCleanTarget);
        Assert.Equal(SoftwareProjectRoot.MakeArtifactOther, old.MakeArtifactType);
    }

    [AvaloniaFact]
    public async Task MakeBuildNeedsNoCompilerKitAndHandlesFailuresAndArtifacts()
    {
        var makefile = Path.Combine(_root, "Makefile");
        await File.WriteAllTextAsync(makefile, "all:\n");
        var terminal = DispatchProxy.Create<ITerminalManagerService, TestTerminal>();
        var proxy = (TestTerminal)(object)terminal;
        using var services = new ServiceCollection().AddSingleton(terminal).BuildServiceProvider();
        var make = new MakeExecutionService(services);
        var errors = DispatchProxy.Create<IErrorService, EmptyProxy>();
        var output = DispatchProxy.Create<IOutputService, EmptyProxy>();
        var explorer = DispatchProxy.Create<IProjectExplorerService, TestExplorer>();
        var provider = new SoftwareProjectActionProvider(new ToolchainKitService(_ => null), null!, output,
            errors, null!, null!, services, make, explorer, NullLogger.Instance);
        var root = new SoftwareProjectRoot(Path.Combine(_root, "test.swproj"))
        {
            BuildSystem = SoftwareProjectRoot.BuildSystemMake
        };

        Assert.True(provider.Supports(root, ProjectActionKind.Build));
        Assert.False(provider.Supports(root, ProjectActionKind.Clean));
        Assert.False(provider.Supports(root, ProjectActionKind.Run));
        var result = await provider.ExecuteAsync(new ProjectActionRequest(root, ProjectActionKind.Build, default));
        Assert.True(result.Success, result.Message);
        Assert.Contains("make --file", proxy.Command);
        Assert.Equal(_root, proxy.WorkingDirectory);
        Assert.DoesNotContain(" -- ", proxy.Command);

        root.MakeCleanTarget = "clean";
        Assert.True(provider.Supports(root, ProjectActionKind.Clean));
        proxy.ExitCode = 2;
        result = await provider.ExecuteAsync(new ProjectActionRequest(root, ProjectActionKind.Clean, default));
        Assert.False(result.Success);
        Assert.Contains("exit code 2", result.Message);
        Assert.Contains("clean", proxy.Command);

        proxy.ExitCode = 0;
        root.MakeArtifactPath = "app.exe";
        root.MakeArtifactType = SoftwareProjectRoot.MakeArtifactHost;
        Assert.True(provider.Supports(root, ProjectActionKind.Run));
        await File.WriteAllTextAsync(Path.Combine(_root, "app.exe"), "binary");
        result = await provider.ExecuteAsync(new ProjectActionRequest(root, ProjectActionKind.Build, default));
        Assert.True(result.Success);
        Assert.Equal(BuildArtifactKind.Executable, Assert.Single(result.Artifacts!).Kind);
        root.MakeArtifactType = SoftwareProjectRoot.MakeArtifactElf;
        Assert.False(provider.Supports(root, ProjectActionKind.Run));
        result = await provider.ExecuteAsync(new ProjectActionRequest(root, ProjectActionKind.Build, default));
        Assert.Equal(BuildArtifactKind.Elf, Assert.Single(result.Artifacts!).Kind);
        File.Delete(Path.Combine(_root, "app.exe"));
        result = await provider.ExecuteAsync(new ProjectActionRequest(root, ProjectActionKind.Build, default));
        Assert.True(result.Success);
        Assert.Empty(result.Artifacts ?? []);

        var explorerProxy = (TestExplorer)(object)explorer;
        explorerProxy.SaveSucceeds = false;
        proxy.Command = "";
        result = await provider.ExecuteAsync(new ProjectActionRequest(root, ProjectActionKind.Build, default));
        Assert.False(result.Success);
        Assert.Empty(proxy.Command);
    }

    [AvaloniaFact]
    public async Task ExplorerMenuAcceptsMakefilesForAnyRootAndDisplaysReadErrors()
    {
        var explorer = DispatchProxy.Create<IProjectExplorerService, TestExplorer>();
        using var services = new ServiceCollection().BuildServiceProvider();
        var menuService = new MakeExplorerContextMenu(explorer, new MakeExecutionService(services), NullLogger.Instance);
        var file = DispatchProxy.Create<IProjectFile, TestFile>();
        var fileProxy = (TestFile)(object)file;
        fileProxy.Path = Path.Combine(_root, "Makefile");
        await File.WriteAllTextAsync(fileProxy.Path, "all:\nclean:\n");

        var items = new List<MenuItemModel>();
        menuService.Construct([file], items);
        var menu = Assert.Single(items);
        await menuService.PopulateAsync(menu, file);
        Assert.Equal(["all", "clean"], menu.Items!.Select(x => x.Header));

        File.Delete(fileProxy.Path);
        await menuService.PopulateAsync(menu, file);
        Assert.Equal("Could not read Makefile", Assert.Single(menu.Items!).Header);
        fileProxy.Path = Path.Combine(_root, "other.mk");
        items.Clear();
        menuService.Construct([file], items);
        Assert.Empty(items);
    }

    [Fact]
    public async Task MissingTerminalAndMissingMakefileFail()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var make = new MakeExecutionService(services);
        var path = Path.Combine(_root, "Makefile");
        var result = await make.ExecuteAsync(path, null, "test");
        Assert.False(result.Success);
        Assert.Contains("not found", result.Message);
        await File.WriteAllTextAsync(path, "all:\n");
        result = await make.ExecuteAsync(path, null, "test");
        Assert.False(result.Success);
        Assert.Contains("terminal", result.Message);
    }

    [Fact]
    public async Task TerminalTimeoutAndCancellationAreNotSuccess()
    {
        var path = Path.Combine(_root, "Makefile");
        await File.WriteAllTextAsync(path, "all:\n");
        var terminal = DispatchProxy.Create<ITerminalManagerService, TestTerminal>();
        var proxy = (TestTerminal)(object)terminal;
        proxy.TimedOut = true;
        using var services = new ServiceCollection().AddSingleton(terminal).BuildServiceProvider();
        var make = new MakeExecutionService(services);
        var timedOut = await make.ExecuteAsync(path, "all", "test");
        Assert.False(timedOut.Success);
        Assert.Contains("timed out", timedOut.Message);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var cancelledResult = await make.ExecuteAsync(path, "all", "test", cancelled.Token);
        Assert.False(cancelledResult.Success);
        Assert.Contains("cancelled", cancelledResult.Message);
    }

    public class TestTerminal : DispatchProxy
    {
        public string Command { get; set; } = "";
        public string? WorkingDirectory { get; private set; }
        public int ExitCode { get; set; }
        public bool TimedOut { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(ITerminalManagerService.ExecuteInTerminalAsync))
            {
                Command = (string)args![0]!;
                WorkingDirectory = (string?)args[3];
                return Task.FromResult(new TerminalExecutionResult("", ExitCode, TimedOut));
            }
            throw new NotSupportedException(targetMethod?.Name);
        }
    }

    public class EmptyProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => null;
    }

    public class TestExplorer : DispatchProxy
    {
        public bool SaveSucceeds { get; set; } = true;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.Name == nameof(IProjectExplorerService.SaveOpenFilesForProjectAsync)
                ? Task.FromResult(SaveSucceeds)
                : throw new NotSupportedException(targetMethod?.Name);
    }

    public class TestFile : DispatchProxy
    {
        public string Path { get; set; } = "";
        public IProjectRoot? Root { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.Name switch
            {
                "get_FullPath" => Path,
                "get_Root" => Root,
                _ => throw new NotSupportedException(targetMethod?.Name)
            };
    }
}
