using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OneWare.Core.ViewModels.Controls;
using OneWare.Core.Views.Controls;
using Xunit;

namespace OneWare.Core.UnitTests;

public sealed class CustomNotificationViewTests : IDisposable
{
    private readonly Window _window;
    private readonly WindowNotificationManager _manager;

    public CustomNotificationViewTests()
    {
        var style = new Uri("avares://OneWare.Core/Styles/NotificationCard.axaml");
        _window = new Window { Width = 600, Height = 500 };
        _window.Styles.Add(new StyleInclude(style) { Source = style });
        _window.DataTemplates.Add(
            new FuncDataTemplate<CustomNotificationViewModel>((_, _) => new CustomNotificationView()));
        _window.Show();
        _manager = new WindowNotificationManager(_window) { Position = NotificationPosition.TopRight, MaxItems = 3 };
        Layout();
    }

    public void Dispose()
    {
        _window.Close();
    }

    [AvaloniaTheory]
    [InlineData(NotificationType.Information, "InfoBrush")]
    [InlineData(NotificationType.Success, "SuccessBrush")]
    [InlineData(NotificationType.Warning, "WarningBrush")]
    [InlineData(NotificationType.Error, "ErrorBrush")]
    public void ShowsType(NotificationType type, string brush)
    {
        var view = Show(type, TimeSpan.Zero);

        var icon = view.FindControl<PathIcon>("TypeIcon")!;
        Assert.Equal(((ISolidColorBrush)_window.FindResource(_window.ActualThemeVariant, brush)!).Color,
            ((ISolidColorBrush)icon.Foreground!).Color);
        Assert.NotNull(icon.Data);
    }

    [AvaloniaFact]
    public async Task ClosesAfterItsLifetimeAndIsRemoved()
    {
        var card = GetCard(Show(NotificationType.Success, TimeSpan.FromMilliseconds(200)));

        await WaitAsync(() => card.IsClosing);
        Assert.True(card.IsClosing);

        // Runs the animation, which ends with removing the card
        await WaitAsync(() => card.GetVisualParent() == null);
        Assert.Null(card.GetVisualParent());
    }

    [AvaloniaFact]
    public async Task StaysOpenWhileThePointerIsOverIt()
    {
        var card = GetCard(Show(NotificationType.Success, TimeSpan.FromMilliseconds(300)));
        await WaitAsync(() => card.Opacity >= 1);

        var center = card.TranslatePoint(new Point(card.Bounds.Width / 2, card.Bounds.Height / 2), _window)!.Value;
        _window.MouseMove(center);
        Assert.True(card.IsPointerOver);
        await Task.Delay(600);
        Assert.False(card.IsClosing);

        _window.MouseMove(new Point(5, 495));
        await WaitAsync(() => card.IsClosing);
        Assert.True(card.IsClosing);
    }

    [AvaloniaFact]
    public async Task StaysOpenWithoutLifetime()
    {
        var view = Show(NotificationType.Information, TimeSpan.Zero);
        await Task.Delay(200);

        Assert.False(view.FindControl<Border>("RemainingTime")!.IsVisible);
        Assert.False(GetCard(view).IsClosing);
    }

    [AvaloniaFact]
    public void ButtonsCloseTheNotification()
    {
        var executed = 0;
        var action = Show(NotificationType.Information, TimeSpan.Zero, "Download", () => executed++);
        var dismissed = Show(NotificationType.Information, TimeSpan.Zero, "Download", () => executed++);

        Click(action.FindControl<Button>("ActionButton")!);
        Click(dismissed.FindControl<Button>("CloseButton")!);

        Assert.Equal(1, executed);
        Assert.True(GetCard(action).IsClosing);
        Assert.True(GetCard(dismissed).IsClosing);
    }

    [AvaloniaFact]
    public void ContentReachesTheEdgesAndTheButtonHasTheNormalHeight()
    {
        var view = Show(NotificationType.Information, TimeSpan.FromSeconds(5), "Download", () => { });

        var border = GetCard(view).GetVisualDescendants().OfType<Border>().First(x => x.Classes.Contains("overlay"));
        Assert.Equal(border.Bounds.Width - 2, view.FindControl<Border>("RemainingTime")!.Bounds.Width);
        Assert.Equal((double)_window.FindResource("ThemeControlHeight")!,
            view.FindControl<Button>("ActionButton")!.Bounds.Height);
    }

    private CustomNotificationView Show(NotificationType type, TimeSpan lifetime, string? button = null,
        Action? action = null)
    {
        var model = new CustomNotificationViewModel("Title", "Message", type, lifetime, button, action);
        _manager.Show(model);
        Layout();
        return _window.GetVisualDescendants().OfType<CustomNotificationView>().Single(x => x.DataContext == model);
    }

    private void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        button.Command?.Execute(null);
    }

    private static NotificationCard GetCard(Visual view)
    {
        return view.FindAncestorOfType<NotificationCard>()!;
    }

    private void Layout()
    {
        Dispatcher.UIThread.RunJobs();
        _window.UpdateLayout();
    }

    private async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(20);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Layout();
        }
    }
}
