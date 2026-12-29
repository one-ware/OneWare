using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.VisualTree;
using OneWare.Essentials.Controls;

namespace OneWare.Core.Behaviors;

/// <summary>
///     Moves the window when the title bar is dragged and maximizes it on double click. Only used on Linux: there,
///     Avalonia hands every press on a title bar to the window manager, so double clicks never arrive.
/// </summary>
public static class TitleBarBehavior
{
    private const double DragDistance = 3;

    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsEnabled", typeof(TitleBarBehavior));

    public static readonly AttachedProperty<bool> HideInAdvancedWindowProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("HideInAdvancedWindow", typeof(TitleBarBehavior));

    private static readonly AttachedProperty<PointerPressedEventArgs?> PressedProperty =
        AvaloniaProperty.RegisterAttached<Control, PointerPressedEventArgs?>("Pressed", typeof(TitleBarBehavior));

    static TitleBarBehavior()
    {
        IsEnabledProperty.Changed.AddClassHandler<Control>((control, e) =>
        {
            control.PointerPressed -= OnPressed;
            control.PointerMoved -= OnMoved;
            control.PointerReleased -= OnReleased;
            if (!e.GetNewValue<bool>()) return;

            WindowDecorationProperties.SetElementRole(control, WindowDecorationsElementRole.None);
            control.PointerPressed += OnPressed;
            control.PointerMoved += OnMoved;
            control.PointerReleased += OnReleased;
        });

        HideInAdvancedWindowProperty.Changed.AddClassHandler<Control>((control, e) =>
        {
            control.AttachedToVisualTree -= HideInAdvancedWindow;
            if (e.GetNewValue<bool>()) control.AttachedToVisualTree += HideInAdvancedWindow;
        });
    }

    public static bool GetHideInAdvancedWindow(Control control)
    {
        return control.GetValue(HideInAdvancedWindowProperty);
    }

    public static void SetHideInAdvancedWindow(Control control, bool value)
    {
        control.SetValue(HideInAdvancedWindowProperty, value);
    }

    private static void HideInAdvancedWindow(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Control control) control.IsVisible = FindWindow(control) is not AdvancedWindow;
    }

    public static bool GetIsEnabled(Control control)
    {
        return control.GetValue(IsEnabledProperty);
    }

    public static void SetIsEnabled(Control control, bool value)
    {
        control.SetValue(IsEnabledProperty, value);
    }

    private static void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control control || !e.GetCurrentPoint(control).Properties.IsLeftButtonPressed) return;

        if (e.ClickCount != 2)
        {
            control.SetValue(PressedProperty, e);
            return;
        }

        control.ClearValue(PressedProperty);
        if (FindWindow(control) is not { CanMaximize: true, CanResize: true } window) return;
        window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        e.Handled = true;
    }

    private static void OnMoved(object? sender, PointerEventArgs e)
    {
        // The window manager takes over the pointer once the window moves, so a click must not start it yet
        if (sender is not Control control || control.GetValue(PressedProperty) is not { } pressed) return;

        var distance = e.GetPosition(control) - pressed.GetPosition(control);
        if (Math.Abs(distance.X) < DragDistance && Math.Abs(distance.Y) < DragDistance) return;

        control.ClearValue(PressedProperty);
        FindWindow(control)?.BeginMoveDrag(pressed);
    }

    private static void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        (sender as Control)?.ClearValue(PressedProperty);
    }

    // The decorations are next to the window in the visual tree, not inside of it
    private static Window? FindWindow(Control control)
    {
        return control.GetVisualAncestors().SelectMany(x => x.GetVisualChildren().Prepend(x)).OfType<Window>()
            .FirstOrDefault();
    }
}
