using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace OneWare.Essentials.EditorExtensions;

internal static class EditorPopupHelper
{
    /// <summary>
    ///     Shows the popup inside the window where that is needed: for the transparency effects, which only see the
    ///     content of the same window, and on Wayland, where native popups that change their size or position while they
    ///     are open are drawn stretched and at their previous place.
    /// </summary>
    public static void UseOverlayLayerIfNeeded(Popup popup, Visual target)
    {
        if (TopLevel.GetTopLevel(target) is not { } topLevel) return;

        // The Wayland backend is the only one on Linux without a handle
        var isWayland = OperatingSystem.IsLinux() && topLevel.TryGetPlatformHandle() == null;
        popup.ShouldUseOverlayLayer = isWayland || topLevel.Classes.Contains("glass");
    }
}
