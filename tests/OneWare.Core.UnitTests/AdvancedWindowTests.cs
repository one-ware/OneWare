using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using OneWare.Essentials.Controls;
using Xunit;

namespace OneWare.Core.UnitTests;

public class AdvancedWindowTests
{
    [AvaloniaTheory]
    [InlineData(WindowState.Normal)]
    [InlineData(WindowState.Maximized)]
    public void LeavingFullScreenRestoresTheStateBefore(WindowState state)
    {
        var window = new AdvancedWindow { WindowState = state };

        window.ToggleFullScreen();
        Assert.Equal(WindowState.FullScreen, window.WindowState);
        Assert.Equal(!OperatingSystem.IsMacOS(), window.ShowFullScreenButtons);

        window.ToggleFullScreen();
        Assert.Equal(state, window.WindowState);
        Assert.False(window.ShowFullScreenButtons);
        Assert.Equal(0, window.FullScreenTitleBarHeight);
    }

    [AvaloniaFact]
    public void TitleBarHeightDoesNotDependOnTheWindowState()
    {
        var window = new AdvancedWindow { TitleBarHeight = 40, WindowState = WindowState.Maximized };

        Assert.Equal(40, window.ExtendClientAreaTitleBarHeightHint);
    }
}
