using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;
using OneWare.ProjectExplorer.ViewModels;
using OneWare.ProjectExplorer.Views;
using OneWare.ProjectSystem.Models;
using Xunit;

namespace OneWare.ProjectExplorer.UnitTests;

public sealed class ProjectExplorerExpandTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "oneware-tests", Guid.NewGuid().ToString("N"));
    private readonly TestExplorer _explorer = new();
    private Window? _window;

    public ProjectExplorerExpandTests()
    {
        ContainerLocator.SetContainer(new ProjectFolderTests.TestServices());
        for (var i = 0; i < 40; i++)
        for (var j = 0; j < 3; j++)
        {
            Directory.CreateDirectory(Path.Combine(_path, $"d{i:00}", $"s{j}"));
            File.WriteAllText(Path.Combine(_path, $"d{i:00}", $"s{j}", "a.txt"), "");
            File.WriteAllText(Path.Combine(_path, $"d{i:00}", $"f{j}.txt"), "");
        }
    }

    public void Dispose()
    {
        _window?.Close();
        Directory.Delete(_path, true);
    }

    [AvaloniaFact]
    public async Task RevealedFileIsShownInItsFolders()
    {
        var (root, tree) = await ShowAsync();

        // Expands the inner folder first, which has no row yet
        _explorer.ExpandToRoot(root.GetEntry(Path.Combine("d01", "s1", "a.txt"))!);
        await SettleAsync();

        Assert.Contains("a.txt", Cells(tree).Select(x => ((IProjectExplorerNode)x.DataContext!).Header));
        AssertInSync(tree);
    }

    [AvaloniaFact]
    public async Task DoubleClickAndArrowKeysLoadTheFolder()
    {
        var (root, tree) = await ShowAsync();
        var folder = (IProjectFolder)root.GetLoadedEntry("d01")!;

        Click(Cells(tree).Single(x => x.DataContext == folder), 2);
        await SettleAsync();
        Assert.Equal(6, folder.Children!.Count);
        AssertInSync(tree);

        _window!.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        await SettleAsync();
        Assert.False(folder.IsExpanded);

        _window!.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        await SettleAsync();
        Assert.Equal(6, folder.Children!.Count);
        AssertInSync(tree);
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task RowsStayInSyncWithFolders(int seed)
    {
        var (root, tree) = await ShowAsync();
        var random = new Random(seed);

        for (var step = 0; step < 40; step++)
        {
            var cells = Cells(tree).Where(x => x.ShowExpander && Center(x).Y is > 55 and < 320).ToArray();
            var cell = cells.Length > 0 ? cells[random.Next(cells.Length)] : null;

            switch (random.Next(7))
            {
                case 0 when cell != null:
                    Click(cell.GetVisualDescendants().OfType<ToggleButton>().First(), 1);
                    break;
                case 1 when cell != null:
                    Click(cell, 2);
                    break;
                case 2:
                    _window!.MouseWheel(new Point(100, 100), new Vector(0, random.Next(-8, 9)));
                    break;
                case 3:
                    await root.RefreshAsync(true);
                    break;
                case 4:
                    PhysicalKey[] keys = [PhysicalKey.ArrowRight, PhysicalKey.ArrowLeft, PhysicalKey.ArrowDown];
                    _window!.KeyPressQwerty(keys[random.Next(keys.Length)], RawInputModifiers.None);
                    break;
                case 5:
                    _explorer.ExpandToRoot(root.GetEntry(Path.Combine($"d{random.Next(40):00}", "s1", "a.txt"))!);
                    break;
                case 6:
                    var folders = root.Children!.OfType<IProjectFolder>().ToArray();
                    if (folders.Length == 0) break;
                    var folder = folders[random.Next(folders.Length)];
                    folder.IsExpanded = !folder.IsExpanded;
                    break;
            }

            if (random.Next(3) == 0) continue;
            await SettleAsync();
            AssertInSync(tree);
        }
    }

    private static void AssertInSync(TreeDataGrid tree)
    {
        foreach (var cell in Cells(tree))
        {
            if (cell.DataContext is not IProjectFolder folder) continue;
            Assert.True(folder.IsExpanded == cell.IsExpanded,
                $"{folder.RelativePath} is expanded: {folder.IsExpanded}, its row: {cell.IsExpanded}");
            Assert.False(folder.IsExpanded && folder.Children!.Any(x => x is LoadingDummyNode),
                $"{folder.RelativePath} is not loaded");
        }
    }

    private async Task<(TestRoot, TreeDataGrid)> ShowAsync()
    {
        var root = new TestRoot(_path);
        await root.InitializeAsync();
        _explorer.AddProject(root);
        var view = new ProjectExplorerView();
        _window = new Window { Width = 300, Height = 330 };
        _window.Styles.Add(new StyleInclude((Uri?)null)
            { Source = new Uri("avares://OneWare.Essentials/Styles/Controls/TreeDataGrid.axaml") });
        _window.Content = view;
        _window.Show();
        var tree = view.GetVisualDescendants().OfType<TreeDataGrid>().First();
        tree.Source = _explorer.Source;
        // Same as ProjectExplorerViewModel.DoubleTab, which needs all services
        tree.DoubleTapped += (_, _) =>
        {
            if (_explorer.SelectedItems is [IProjectFolder folder]) folder.IsExpanded = !folder.IsExpanded;
        };
        await SettleAsync();
        root.IsExpanded = true;
        await SettleAsync();
        Assert.True(Cells(tree).Length > 5);
        return (root, tree);
    }

    private static TreeDataGridExpanderCell[] Cells(TreeDataGrid tree) =>
        tree.GetVisualDescendants().OfType<TreeDataGridExpanderCell>()
            .Where(x => x.IsEffectivelyVisible && x.DataContext != null).ToArray();

    private Point Center(Visual v) => v.TranslatePoint(new Point(v.Bounds.Width / 2, v.Bounds.Height / 2), _window!) ?? default;

    private void Click(Visual v, int count)
    {
        var p = Center(v);
        for (var i = 0; i < count; i++)
        {
            _window!.MouseMove(p);
            _window!.MouseDown(p, MouseButton.Left);
            _window!.MouseUp(p, MouseButton.Left);
        }
    }

    private static async Task SettleAsync()
    {
        for (var i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(2);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class TestExplorer() : ProjectViewModelBase("Test");

    private sealed class TestRoot(string path) : ProjectRoot(path)
    {
        public override string ProjectPath => RootFolderPath;
        public override string ProjectTypeId => "Test";
        public override bool IsPathIncluded(string path) => true;
        public override bool IsDirectoryExcluded(string relativePath) => false;
        public override void IncludePath(string path) { }
    }
}
