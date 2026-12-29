using Avalonia.Headless.XUnit;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;
using OneWare.ProjectExplorer.ViewModels;
using OneWare.ProjectSystem.Models;
using Xunit;

namespace OneWare.ProjectExplorer.UnitTests;

public sealed class ProjectFolderTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "oneware-tests", Guid.NewGuid().ToString("N"));

    public ProjectFolderTests()
    {
        ContainerLocator.SetContainer(new TestServices());
        Write("top.vhd", ".gitignore", ".git/config", ".vscode/settings.json", "src/a.vhd", "build/out/x.o");
    }

    public void Dispose()
    {
        Directory.Delete(_path, true);
    }

    [AvaloniaFact]
    public async Task HiddenEntriesAreShownAndMarkedButVersionControlIsNot()
    {
        var root = await LoadAsync();

        Assert.Equal([".vscode", "build", "src", ".gitignore", "top.vhd"], Names(root).Order(FoldersFirst(root)));
        Assert.Equal([".gitignore", ".vscode"],
            root.Children!.Where(x => x.IsHidden).Select(x => x.Header).Order(StringComparer.Ordinal));
    }

    [AvaloniaFact]
    public async Task ChangingShowHiddenFilesKeepsTheOtherEntries()
    {
        var root = await LoadAsync();
        var source = root.GetLoadedEntry("src");

        root.ShowHiddenFiles = false;
        await root.RefreshAsync(true);

        Assert.Equal(["build", "src", "top.vhd"], Names(root));
        Assert.Same(source, root.GetLoadedEntry("src"));

        root.ShowHiddenFiles = true;
        await root.RefreshAsync(true);

        Assert.Equal(5, root.Children!.Count);
        Assert.Same(source, root.GetLoadedEntry("src"));
    }

    [AvaloniaFact]
    public async Task RefreshAddsAndRemovesFilesWithoutExpandingFolders()
    {
        var root = await LoadAsync();
        var build = (IProjectFolder)root.GetLoadedEntry("build")!;

        Write(".editorconfig", "build/y.o");
        File.Delete(Path.Combine(_path, "top.vhd"));
        await root.RefreshAsync();
        await build.RefreshAsync();

        Assert.Contains(".editorconfig", Names(root));
        Assert.DoesNotContain("top.vhd", Names(root));
        Assert.DoesNotContain(".git", Names(root));
        Assert.False(build.IsExpanded);
        Assert.IsType<LoadingDummyNode>(Assert.Single(build.Children!));
    }

    [AvaloniaFact]
    public async Task FolderWithOnlyIgnoredOrHiddenContentCanNotBeExpanded()
    {
        Write("empty/.git/config", "hidden/.env");
        var root = await LoadAsync();

        Assert.Empty(root.GetLoadedEntry("empty")!.Children!);
        Assert.Single(root.GetLoadedEntry("hidden")!.Children!);

        root.ShowHiddenFiles = false;
        await root.RefreshAsync(true);

        Assert.Empty(root.GetLoadedEntry("hidden")!.Children!);
    }

    [AvaloniaFact]
    public async Task ToolsNeverGetHiddenFiles()
    {
        Write(".cache/generated.vhd");
        var root = await LoadAsync();

        Assert.True(root.ShowHiddenFiles);
        Assert.Equal([Path.Combine("src", "a.vhd"), "top.vhd"],
            root.GetFiles("*.vhd").Order(StringComparer.Ordinal));
        Assert.Equal(["a.vhd"], root.GetFiles("src/*.vhd", false).Select(Path.GetFileName));

        var visible = root.GetFiles("*", true, true).ToArray();
        Assert.Contains(".gitignore", visible);
        Assert.Contains(Path.Combine(".cache", "generated.vhd"), visible);
        Assert.DoesNotContain(visible, x => x.StartsWith(".git" + Path.DirectorySeparatorChar));
    }

    [AvaloniaFact]
    public async Task ExcludedFoldersAreNotShown()
    {
        var root = await LoadAsync("build");

        Assert.DoesNotContain("build", Names(root));
        Assert.DoesNotContain(Path.Combine("build", "out", "x.o"), root.GetFiles());
    }

    [AvaloniaFact]
    public async Task EntryOfUnloadedFolderSurvivesExpanding()
    {
        var root = await LoadAsync();

        var file = root.GetFile(Path.Combine("src", "a.vhd"));
        var folder = (IProjectFolder)root.GetLoadedEntry("src")!;
        folder.IsExpanded = true;
        await folder.RefreshAsync();

        Assert.Same(file, Assert.Single(folder.Children!));
    }

    [AvaloniaFact]
    public async Task VersionControlFilesAreNotAddedToTheTree()
    {
        var root = await LoadAsync();

        Assert.Null(root.GetEntry(Path.Combine(".git", "config")));
        Assert.Null(root.GetLoadedEntry(".git"));
    }

    [AvaloniaFact]
    public async Task NewNamesWithDotsGetASuffixAtTheRightPlace()
    {
        var root = await LoadAsync();

        Assert.Equal(".gitignore1", root.AddFile(".gitignore", true).Name);
        Assert.Equal("top1.vhd", root.AddFile("top.vhd", true).Name);
        root.AddFolder("v1.2", true);
        Assert.Equal("v1.21", root.AddFolder("v1.2", true).Name);
        Assert.Equal("new", root.AddFolder(Path.Combine("src", "new"), true).Name);
        Assert.False(Directory.Exists(Path.Combine(_path, "src1")));
    }

    [AvaloniaFact]
    public async Task SearchSelectsFilesInCollapsedFolders()
    {
        Write("src/lib/deep/counter.vhd", "src/lib/adder.vhd");
        var explorer = new TestExplorer();
        var root = await LoadAsync();
        explorer.AddProject(root);

        explorer.SearchString = "counter";
        await explorer.OnSearchAsync();

        var selected = Assert.Single(explorer.SelectedItems);
        Assert.Same(root.GetLoadedEntry(Path.Combine("src", "lib", "deep", "counter.vhd")), selected);
        Assert.True(root.IsExpanded);
    }

    private sealed class TestExplorer() : ProjectViewModelBase("Test");

    private void Write(params string[] files)
    {
        foreach (var file in files)
        {
            var path = Path.Combine(_path, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "");
        }
    }

    private async Task<TestRoot> LoadAsync(string? exclude = null)
    {
        var root = new TestRoot(_path, exclude);
        await root.InitializeAsync();
        return root;
    }

    private static IEnumerable<string> Names(IProjectFolder folder)
    {
        return folder.Children!.Select(x => x.Header);
    }

    private static IComparer<string> FoldersFirst(IProjectFolder folder)
    {
        return Comparer<string>.Create((x, y) =>
        {
            var isFile = (folder.GetLoadedEntry(x) is IProjectFile).CompareTo(folder.GetLoadedEntry(y) is IProjectFile);
            return isFile != 0 ? isFile : string.CompareOrdinal(x, y);
        });
    }

    private sealed class TestRoot : ProjectRoot
    {
        private readonly string? _exclude;

        public TestRoot(string path, string? exclude) : base(path)
        {
            _exclude = exclude;
        }

        public override string ProjectPath => RootFolderPath;
        public override string ProjectTypeId => "Test";

        public override bool IsPathIncluded(string path)
        {
            Assert.False(Path.IsPathRooted(path));
            return !IsDirectoryExcluded(path);
        }

        public override bool IsDirectoryExcluded(string relativePath)
        {
            return _exclude != null && relativePath.Split(Path.DirectorySeparatorChar).Contains(_exclude);
        }

        public override void IncludePath(string path)
        {
        }
    }

    internal sealed class TestServices : IServiceProvider
    {
        public object? GetService(Type serviceType)
        {
            return serviceType == typeof(IFileIconService) ? new TestIcons() : null;
        }
    }

    private sealed class TestIcons : IFileIconService
    {
        public void RegisterFileIcon(string resourceName, params string[] extensions)
        {
        }

        public void RegisterFileIcon(IObservable<Avalonia.Media.IImage> icon, params string[] extensions)
        {
        }

        public IObservable<Avalonia.Media.IImage> GetFileIcon(string extension)
        {
            throw new NotSupportedException();
        }

        public IconModel GetFileIconModel(string extension)
        {
            return new IconModel();
        }
    }
}
