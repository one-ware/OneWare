using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OneWare.Core.ViewModels.Controls;

namespace OneWare.Core.Views.Controls;

public partial class CustomNotificationView : UserControl
{
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _shown = new();
    private NotificationCard? _card;
    private TimeSpan _lifetime;

    public CustomNotificationView()
    {
        InitializeComponent();
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Normal, OnTick);
        _timer.Stop();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        _card = this.FindAncestorOfType<NotificationCard>();
        _lifetime = (DataContext as CustomNotificationViewModel)?.Lifetime ?? TimeSpan.Zero;
        RemainingTime.IsVisible = _card != null && _lifetime > TimeSpan.Zero;
        if (!RemainingTime.IsVisible) return;

        _shown.Restart();
        _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
        _shown.Stop();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        // Leaves enough time to read the message or reach the button
        if (_card is { IsPointerOver: true })
        {
            _shown.Stop();
            return;
        }

        _shown.Start();
        var remaining = 1 - _shown.Elapsed / _lifetime;
        if (RemainingTime.RenderTransform is ScaleTransform scale) scale.ScaleX = Math.Max(0, remaining);
        if (remaining > 0) return;

        _timer.Stop();
        _card?.Close();
    }
}
