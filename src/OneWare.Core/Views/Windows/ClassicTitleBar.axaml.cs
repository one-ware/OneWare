using Avalonia.Controls;

namespace OneWare.Core.Views.Windows;

public partial class ClassicTitleBar : UserControl
{
    public ClassicTitleBar()
    {
        InitializeComponent();
    }

    /// <summary>
    ///     False when the window decorations of the system already show the icon.
    /// </summary>
    public bool ShowIcon
    {
        get => AppIcon.IsVisible;
        set => AppIcon.IsVisible = value;
    }
}
