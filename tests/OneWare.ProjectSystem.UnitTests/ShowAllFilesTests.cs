using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;
using OneWare.ProjectSystem.Models;
using Xunit;

namespace OneWare.ProjectSystem.UnitTests;

public sealed class ShowAllFilesTests : IDisposable
{
    private readonly string _rootPath = Path.Combine(Path.GetTempPath(), "OneWareShowAllFiles_" + Guid.NewGuid());

    public ShowAllFilesTests()
    {
        ContainerLocator.SetContainer(new TestServiceProvider());

        // Only *.v files belong to the test project
        Directory.CreateDirectory(Path.Combine(_rootPath, "src"));
        Directory.CreateDirectory(Path.Combine(_rootPath, "docs"));
        File.WriteAllText(Path.Combine(_rootPath, "top.v"), "");
        File.WriteAllText(Path.Combine(_rootPath, "notes.txt"), "");
        File.WriteAllText(Path.Combine(_rootPath, "src", "a.v"), "");
        File.WriteAllText(Path.Combine(_rootPath, "src", "b.txt"), "");
        File.WriteAllText(Path.Combine(_rootPath, "docs", "readme.md"), "");

        var hidden = Path.Combine(_rootPath, ".hidden");
        File.WriteAllText(hidden, "");
        File.SetAttributes(hidden, File.GetAttributes(hidden) | FileAttributes.Hidden);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_rootPath, true);
        }
        catch
        {
            // ignored
        }
    }

    [AvaloniaFact]
    public async Task ProjectsModeShowsOnlyIncludedEntries()
    {
        var root = await CreateRootAsync();

        Assert.Equal(["src", "top.v"], ChildNames(root));
        Assert.False(root.IsPathVisible("notes.txt"));
    }

    [AvaloniaFact]
    public async Task FilesModeShowsAllNonHiddenEntries()
    {
        var root = await CreateRootAsync();

        root.ShowAllFiles = true;
        await root.RefreshVisibilityAsync();

        Assert.Equal(["docs", "src", "notes.txt", "top.v"], ChildNames(root));
        Assert.True(root.IsPathVisible("notes.txt"));
        Assert.True(root.IsPathVisible(Path.Combine("docs", "readme.md")));
        Assert.False(root.IsPathVisible(".hidden"));
        Assert.False(root.IsPathVisible(Path.Combine("..", "outside.txt")));
    }

    [AvaloniaFact]
    public async Task SwitchingModesKeepsExpandedFoldersExpanded()
    {
        var root = await CreateRootAsync();
        var src = Assert.IsAssignableFrom<IProjectFolder>(root.GetLoadedEntry("src"));
        src.IsExpanded = true;
        Assert.Equal(["a.v"], ChildNames(src));

        root.ShowAllFiles = true;
        await root.RefreshVisibilityAsync();

        Assert.Same(src, root.GetLoadedEntry("src"));
        Assert.True(src.IsExpanded);
        Assert.Equal(["a.v", "b.txt"], ChildNames(src));

        root.ShowAllFiles = false;
        await root.RefreshVisibilityAsync();

        Assert.Same(src, root.GetLoadedEntry("src"));
        Assert.True(src.IsExpanded);
        Assert.Equal(["a.v"], ChildNames(src));
        Assert.Equal(["src", "top.v"], ChildNames(root));
    }

    [AvaloniaFact]
    public async Task CollapsedPreloadedRootIsUpdated()
    {
        var root = await CreateRootAsync();
        Assert.False(root.IsExpanded);

        root.ShowAllFiles = true;
        await root.RefreshVisibilityAsync();

        Assert.Contains("notes.txt", ChildNames(root));
    }

    [AvaloniaFact]
    public async Task ProjectMembershipIsNotChangedByFilesMode()
    {
        var root = await CreateRootAsync();
        root.ShowAllFiles = true;
        await root.RefreshVisibilityAsync();

        Assert.False(root.IsPathIncluded("notes.txt"));
        Assert.DoesNotContain("notes.txt", root.GetFiles());
        Assert.Contains("top.v", root.GetFiles());
    }

    private async Task<TestProjectRoot> CreateRootAsync()
    {
        var root = new TestProjectRoot(_rootPath);
        await root.InitializeAsync();
        return root;
    }

    private static string[] ChildNames(IProjectFolder folder)
    {
        return folder.Children!.OfType<IProjectEntry>().Select(x => x.Name).ToArray();
    }

    private sealed class TestProjectRoot(string rootFolderPath) : ProjectRoot(rootFolderPath)
    {
        public override string ProjectPath => RootFolderPath;

        public override string ProjectTypeId => "Test";

        public override bool IsPathIncluded(string path)
        {
            return Path.GetExtension(path) == ".v";
        }

        public override void IncludePath(string path)
        {
        }
    }

    private sealed class TestServiceProvider : IServiceProvider
    {
        private readonly TestFileIconService _fileIconService = new();

        public object? GetService(Type serviceType)
        {
            if (serviceType == typeof(ILogger)) return NullLogger.Instance;
            if (serviceType == typeof(IFileIconService)) return _fileIconService;
            return null;
        }
    }

    private sealed class TestFileIconService : IFileIconService
    {
        public void RegisterFileIcon(IObservable<IImage> icon, params string[] extensions)
        {
        }

        public void RegisterFileIcon(string resourceName, params string[] extensions)
        {
        }

        public IObservable<IImage> GetFileIcon(string extension)
        {
            throw new NotSupportedException();
        }

        public IconModel GetFileIconModel(string extension)
        {
            return new IconModel();
        }
    }
}
