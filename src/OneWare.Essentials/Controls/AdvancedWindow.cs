using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OneWare.Essentials.ViewModels;

namespace OneWare.Essentials.Controls;

public class AdvancedWindow : Window
{
    public static readonly StyledProperty<bool> ShowTitleProperty =
        AvaloniaProperty.Register<AdvancedWindow, bool>(nameof(ShowTitleProperty), true);

    public static readonly StyledProperty<IImage?> CustomIconProperty =
        AvaloniaProperty.Register<AdvancedWindow, IImage?>(nameof(CustomIcon));

    public static readonly StyledProperty<Control?> TitleBarContentProperty =
        AvaloniaProperty.Register<AdvancedWindow, Control?>(nameof(TitleBarContent));

    public static readonly StyledProperty<Control?> BottomContentProperty =
        AvaloniaProperty.Register<AdvancedWindow, Control?>(nameof(BottomContent));

    public static readonly StyledProperty<HorizontalAlignment> HorizontalAlignmentTitleProperty =
        AvaloniaProperty.Register<AdvancedWindow, HorizontalAlignment>(nameof(HorizontalAlignmentTitle),
            HorizontalAlignment.Left);

    public static readonly StyledProperty<double> TitleBarHeightProperty =
        AvaloniaProperty.Register<AdvancedWindow, double>(nameof(TitleBarHeight), 30);

    public static readonly DirectProperty<AdvancedWindow, double> FullScreenTitleBarHeightProperty =
        AvaloniaProperty.RegisterDirect<AdvancedWindow, double>(nameof(FullScreenTitleBarHeight),
            x => x.FullScreenTitleBarHeight);

    public static readonly DirectProperty<AdvancedWindow, bool> ShowFullScreenButtonsProperty =
        AvaloniaProperty.RegisterDirect<AdvancedWindow, bool>(nameof(ShowFullScreenButtons),
            x => x.ShowFullScreenButtons);

    private double _fullScreenTitleBarHeight;
    private bool _showFullScreenButtons;
    private WindowState _stateBeforeFullScreen;

    public AdvancedWindow()
    {

        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            HorizontalAlignmentTitle = HorizontalAlignment.Center;
            Classes.Add("PlatformOSX");
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            Classes.Add("PlatformWindows");
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            Classes.Add("PlatformLinux");
        }
    }

    protected override Type StyleKeyOverride => typeof(AdvancedWindow);

    public bool ShowTitle
    {
        get => GetValue(ShowTitleProperty);
        set => SetValue(ShowTitleProperty, value);
    }

    public IImage? CustomIcon
    {
        get => GetValue(CustomIconProperty);
        set => SetValue(CustomIconProperty, value);
    }

    public Control? TitleBarContent
    {
        get => GetValue(TitleBarContentProperty);
        set => SetValue(TitleBarContentProperty, value);
    }

    public Control? BottomContent
    {
        get => GetValue(BottomContentProperty);
        set => SetValue(BottomContentProperty, value);
    }

    public HorizontalAlignment HorizontalAlignmentTitle
    {
        get => GetValue(HorizontalAlignmentTitleProperty);
        set => SetValue(HorizontalAlignmentTitleProperty, value);
    }

    /// <summary>
    ///     Height of the title bar and the caption buttons.
    /// </summary>
    public double TitleBarHeight
    {
        get => GetValue(TitleBarHeightProperty);
        set => SetValue(TitleBarHeightProperty, value);
    }

    /// <summary>
    ///     Space above the content for the title bar in full screen, where the window decorations don't reserve any.
    /// </summary>
    public double FullScreenTitleBarHeight
    {
        get => _fullScreenTitleBarHeight;
        private set => SetAndRaise(FullScreenTitleBarHeightProperty, ref _fullScreenTitleBarHeight, value);
    }

    /// <summary>
    ///     True in full screen, where the caption buttons are hidden. macOS shows its own when the pointer is at the top.
    /// </summary>
    public bool ShowFullScreenButtons
    {
        get => _showFullScreenButtons;
        private set => SetAndRaise(ShowFullScreenButtonsProperty, ref _showFullScreenButtons, value);
    }

    /// <summary>
    ///     Enters full screen, or goes back to the state the window had before.
    /// </summary>
    public void ToggleFullScreen()
    {
        WindowState = WindowState == WindowState.FullScreen ? _stateBeforeFullScreen : WindowState.FullScreen;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == WindowStateProperty && change.GetNewValue<WindowState>() == WindowState.FullScreen)
            _stateBeforeFullScreen = change.GetOldValue<WindowState>() == WindowState.Maximized
                ? WindowState.Maximized
                : WindowState.Normal;

        if (change.Property == TitleBarHeightProperty) ExtendClientAreaTitleBarHeightHint = TitleBarHeight;

        if (change.Property == TitleBarHeightProperty || change.Property == WindowStateProperty ||
            change.Property == WindowDecorationMarginProperty ||
            change.Property == IsExtendedIntoWindowDecorationsProperty)
        {
            var isFullScreen = WindowState == WindowState.FullScreen;
            ShowFullScreenButtons = isFullScreen && !RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
            FullScreenTitleBarHeight = isFullScreen && IsExtendedIntoWindowDecorations
                ? Math.Max(0, TitleBarHeight - WindowDecorationMargin.Top)
                : 0;
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (Content is FlexibleWindow { DataContext: FlexibleWindowViewModelBase vm } flexibleWindow)
            vm.OnWindowOpened(flexibleWindow);

        base.OnAttachedToVisualTree(e);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (Content is FlexibleWindow { DataContext: FlexibleWindowViewModelBase vm } flexibleWindow)
            e.Cancel = !vm.OnWindowClosing(flexibleWindow);

        base.OnClosing(e);
    }
}