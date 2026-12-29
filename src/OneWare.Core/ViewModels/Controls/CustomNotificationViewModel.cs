using Avalonia.Controls.Notifications;
using Avalonia.Media;

namespace OneWare.Core.ViewModels.Controls;

public class CustomNotificationViewModel : Notification
{
    /// <param name="expiration">
    ///     Time until the notification closes by itself, or <see cref="TimeSpan.Zero" /> to keep it open.
    /// </param>
    public CustomNotificationViewModel(string title, string message, NotificationType type, TimeSpan expiration,
        string? buttonText = null, Action? buttonAction = null,
        IImage? icon = null, Action? onClick = null, Action? onClose = null) : base(title, message, type,
        // The view closes the notification, because the time stops while the pointer is over it
        TimeSpan.Zero,
        onClick,
        onClose)
    {
        Lifetime = expiration;
        ButtonText = buttonText;
        ButtonAction = buttonAction;
        Icon = icon;
    }

    public TimeSpan Lifetime { get; }

    public Action? ButtonAction { get; set; }
    public string? ButtonText { get; set; }

    public IImage? Icon { get; set; }

    public void ExecuteButton()
    {
        ButtonAction?.Invoke();
    }
}
