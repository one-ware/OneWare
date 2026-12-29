using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm;
using Dock.Model.Mvvm.Controls;
using OneWare.Core.Dock;
using Xunit;

namespace OneWare.Core.UnitTests;

public class ToolWindowsTests
{
    private readonly ToolDock _bottom;
    private readonly ProportionalDock _bottomRow;
    private readonly Factory _factory = new();
    private readonly ToolDock _left;
    private readonly ProportionalDock _leftColumn;
    private readonly RootDock _root;

    public ToolWindowsTests()
    {
        _left = CreateToolDock(Alignment.Left, "Explorer", "Libraries");
        _bottom = CreateToolDock(Alignment.Bottom, "Problems", "Output");
        _leftColumn = CreateColumn(_left);
        _bottomRow = CreateColumn(_bottom);

        var documents = new DocumentDock
        {
            IsCollapsable = false, VisibleDockables = _factory.CreateList<IDockable>(new Document { Title = "File" })
        };
        var main = CreateColumn(_leftColumn, new ProportionalDockSplitter(), documents, new ProportionalDockSplitter(),
            _bottomRow);

        _root = new RootDock
        {
            IsCollapsable = false,
            VisibleDockables = _factory.CreateList<IDockable>(main),
            ActiveDockable = main,
            RightPinnedDockables = _factory.CreateList<IDockable>(new Tool { Title = "Chat" })
        };
        _factory.InitLayout(_root);
    }

    private ToolDock CreateToolDock(Alignment alignment, params string[] titles)
    {
        var tools = titles.Select(IDockable (x) => new Tool { Title = x }).ToArray();
        return new ToolDock
        {
            Alignment = alignment, VisibleDockables = _factory.CreateList(tools), ActiveDockable = tools[0]
        };
    }

    private ProportionalDock CreateColumn(params IDockable[] children)
    {
        return new ProportionalDock { VisibleDockables = _factory.CreateList(children) };
    }

    private ToolWindowState Get(string title)
    {
        return ToolWindows.Get(_root).Single(x => x.Dockable.Title == title);
    }

    [Fact]
    public void ListsDockedAndPinnedToolsWithTheirSide()
    {
        Assert.Equal(
            [
                ("Explorer", ToolWindowSide.Left, true), ("Libraries", ToolWindowSide.Left, false),
                ("Problems", ToolWindowSide.Bottom, true), ("Output", ToolWindowSide.Bottom, false),
                ("Chat", ToolWindowSide.Right, false)
            ],
            ToolWindows.Get(_root).Select(x => (x.Dockable.Title, x.Side, x.IsOpen)));
    }

    [Fact]
    public void WithoutLayoutThereAreNoTools()
    {
        Assert.Empty(ToolWindows.Get(null));
    }

    [Fact]
    public void CollapsingHidesTheDockAndItsColumnButKeepsTheTools()
    {
        ToolWindows.SetCollapsed(_left, true);

        Assert.True(ToolWindows.IsCollapsed(_left));
        Assert.True(_leftColumn.IsEmpty);
        Assert.False(_bottomRow.IsEmpty);
        Assert.False(((IDock)_leftColumn.Owner!).IsEmpty);
        Assert.Equal(2, _left.VisibleDockables!.Count);
        Assert.False(Get("Explorer").IsOpen);
        Assert.True(Get("Problems").IsOpen);
    }

    [Fact]
    public void ExpandingRestoresTheColumn()
    {
        ToolWindows.SetCollapsed(_left, true);
        ToolWindows.SetCollapsed(_left, false);

        Assert.False(ToolWindows.IsCollapsed(_left));
        Assert.False(_leftColumn.IsEmpty);
        Assert.True(Get("Explorer").IsOpen);
    }

    [Fact]
    public void ColumnStaysVisibleWhileAnotherDockIsOpen()
    {
        var second = CreateToolDock(Alignment.Left, "Source Control");
        _factory.AddDockable(_leftColumn, second);

        ToolWindows.SetCollapsed(_left, true);
        Assert.False(_leftColumn.IsEmpty);

        ToolWindows.SetCollapsed(second, true);
        Assert.True(_leftColumn.IsEmpty);
    }

    [Fact]
    public void AddingAToolOpensACollapsedDock()
    {
        ToolWindows.SetCollapsed(_bottom, true);

        _factory.AddDockable(_bottom, new Tool { Title = "Terminal" });

        Assert.False(ToolWindows.IsCollapsed(_bottom));
        Assert.False(_bottomRow.IsEmpty);
    }

    [Fact]
    public void AnEmptyDockIsNotCollapsed()
    {
        var empty = CreateToolDock(Alignment.Right, "Tool");
        empty.VisibleDockables!.Clear();
        empty.IsEmpty = true;

        Assert.False(ToolWindows.IsCollapsed(empty));
        ToolWindows.SetCollapsed(empty, false);
        Assert.True(empty.IsEmpty);
    }
}
