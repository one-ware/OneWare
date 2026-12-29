using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using OneWare.Core.Behaviors;
using Xunit;

namespace OneWare.Core.UnitTests;

public class TitleBarBehaviorTests
{
    [AvaloniaFact]
    public void DoubleClickTogglesMaximized()
    {
        var window = Show(new Window());

        DoubleClick(window);
        Assert.Equal(WindowState.Maximized, window.WindowState);

        // A third click in a row would count as a triple click
        window.MouseMove(new Point(100, 15));
        DoubleClick(window, new Point(100, 15));
        Assert.Equal(WindowState.Normal, window.WindowState);
        window.Close();
    }

    [AvaloniaFact]
    public void ClickAndRightClicksDoNotMaximize()
    {
        var window = Show(new Window());

        window.MouseDown(new Point(20, 15), MouseButton.Left);
        window.MouseUp(new Point(20, 15), MouseButton.Left);
        window.MouseDown(new Point(150, 15), MouseButton.Right);
        window.MouseUp(new Point(150, 15), MouseButton.Right);
        window.MouseDown(new Point(150, 15), MouseButton.Right);
        window.MouseUp(new Point(150, 15), MouseButton.Right);

        Assert.Equal(WindowState.Normal, window.WindowState);
        window.Close();
    }

    [AvaloniaFact]
    public void WindowThatCannotBeResizedStaysAsItIs()
    {
        var window = Show(new Window { CanResize = false });

        DoubleClick(window);

        Assert.Equal(WindowState.Normal, window.WindowState);
        window.Close();
    }

    private static Window Show(Window window)
    {
        var titleBar = new Border { Height = 30, Background = Brushes.Transparent };
        WindowDecorationProperties.SetElementRole(titleBar, WindowDecorationsElementRole.TitleBar);
        TitleBarBehavior.SetIsEnabled(titleBar, true);
        // The window manager would get the clicks otherwise
        Assert.Equal(WindowDecorationsElementRole.None, WindowDecorationProperties.GetElementRole(titleBar));

        titleBar.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        window.Width = window.Height = 300;
        window.Content = titleBar;
        window.Show();
        window.UpdateLayout();
        return window;
    }

    private static void DoubleClick(Window window, Point? position = null)
    {
        var point = position ?? new Point(20, 15);
        for (var i = 0; i < 2; i++)
        {
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
        }
    }
}
