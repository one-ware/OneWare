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

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleBarHeightProperty ||
            (change.Property == WindowStateProperty && RuntimeInformation.IsOSPlatform(OSPlatform.Windows)))
        {
            // Maximized windows extend 7px beyond the screen edge on Windows
            var offScreen = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) &&
                            WindowState is WindowState.Maximized or WindowState.FullScreen
                ? 7
                : 0;
            ExtendClientAreaTitleBarHeightHint = TitleBarHeight + offScreen;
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