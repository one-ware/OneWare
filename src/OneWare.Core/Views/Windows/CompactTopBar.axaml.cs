using Avalonia.Controls;

namespace OneWare.Core.Views.Windows;

public partial class CompactTopBar : UserControl
{
    public CompactTopBar()
    {
        InitializeComponent();
    }

    /// <summary>
    ///     False when the operating system shows the menu (macOS).
    /// </summary>
    public bool ShowMenu
    {
        get => MainMenu.IsVisible;
        set => MainMenu.IsVisible = value;
    }
}
