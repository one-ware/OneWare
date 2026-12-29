using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Model.Mvvm.Controls;
using OneWare.Core.Dock;
using OneWare.Core.ViewModels.Windows;
using OneWare.Core.Views.Windows;
using Xunit;

namespace OneWare.Core.UnitTests;

public class ToolWindowBarTests
{
    [AvaloniaTheory]
    [InlineData(ToolWindowSide.Left)]
    [InlineData(ToolWindowSide.Right)]
    public void BothBarsAreSlim(ToolWindowSide side)
    {
        var bar = new ToolWindowBar { Side = side };
        bar.TopItems.Add(new ToolWindowItem(new Tool { Title = "AI Chat" }, null!));
        var window = new Window { Width = 200, Height = 200, Content = new DockPanel { Children = { bar } } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        var button = bar.GetVisualDescendants().OfType<Button>().Single(x => x.Classes.Contains("tool-window"));
        var icon = button.GetVisualDescendants().OfType<Image>().Single();

        Assert.Equal(32, bar.Bounds.Width);
        Assert.Equal(new Size(26, 26), button.Bounds.Size);
        Assert.Equal(16, icon.Width);
        window.Close();
    }
}
