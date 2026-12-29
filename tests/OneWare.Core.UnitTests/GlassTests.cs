using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using OneWare.Core.Extensions;
using OneWare.Core.Views.Windows;
using OneWare.Essentials.Controls;
using Xunit;

namespace OneWare.Core.UnitTests;

public class GlassTests
{
    [AvaloniaFact]
    public void AppStylesContainTheControlThemes()
    {
        var app = new App();
        app.Initialize();

        // Overriding the resources of SimpleTheme removes them, the window then stays almost empty
        foreach (var type in new[] { typeof(Window), typeof(Button), typeof(TreeViewItem), typeof(ListBox) })
            Assert.True(app.TryGetResource(type, app.ActualThemeVariant, out _), type.Name);
        Assert.True(app.TryGetResource("ThemeGlassBrush", app.ActualThemeVariant, out _));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void FlyoutsAreOnlyBlurredWithTheClass(bool glass)
    {
        var (window, input) = Show(glass);
        var flyout = new Flyout { Content = new TextBlock { Text = "Text" } };
        flyout.ShowAt(input);
        Dispatcher.UIThread.RunJobs();

        var presenter = ((Control)flyout.Content!).FindAncestorOfType<FlyoutPresenter>()!;
        var surface = presenter.GetVisualDescendants().OfType<Border>().First(x => x.Name == "LayoutRoot");
        if (glass) Assert.Same(window, TopLevel.GetTopLevel(presenter));
        Assert.Equal(glass, surface.BackdropEffect is IBlurEffect);

        flyout.Hide();
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void TitleBarOnlyGlowsWithTheClass(bool glass)
    {
        var (window, _) = Show(glass);

        var glow = window.GetVisualDescendants().OfType<Border>().Single(x => x.Name == "PART_Glow");
        Assert.Equal(glass, glow.Background != null);
        Assert.False(glow.IsHitTestVisible);

        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void PaletteClosesAndReturnsTheFocus(bool byClick)
    {
        var (window, input) = Show(true);
        input.Focus();

        var search = new TextBox();
        var view = new FlexibleWindow { Content = search, PrefWidth = 200, CloseOnDeactivated = true };
        CommandManagerPopup.Show(window, view);
        Dispatcher.UIThread.RunJobs();
        search.Focus();
        Assert.True(view.IsAttachedToVisualTree());
        Assert.True(search.IsFocused);

        if (byClick)
        {
            window.MouseDown(new Point(10, 390), MouseButton.Left);
            window.MouseUp(new Point(10, 390), MouseButton.Left);
        }
        else
        {
            view.Close();
        }

        Dispatcher.UIThread.RunJobs();
        Assert.False(view.IsAttachedToVisualTree());
        Assert.True(input.IsFocused);
        window.Close();
    }

    [AvaloniaFact]
    public void PaletteStaysOpenWhileItShowsADialog()
    {
        var (window, _) = Show(true);
        var view = new FlexibleWindow { Content = new TextBox(), PrefWidth = 200, CloseOnDeactivated = true };
        CommandManagerPopup.Show(window, view);
        view.CloseOnDeactivated = false;
        Dispatcher.UIThread.RunJobs();

        window.MouseDown(new Point(10, 390), MouseButton.Left);
        window.MouseUp(new Point(10, 390), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.True(view.IsAttachedToVisualTree());
        window.Close();
    }

    [AvaloniaFact]
    public void ShimmerRendersAndStops()
    {
        var text = new ShimmerTextBlock { Text = "Thinking..." };
        var window = new Window { Width = 300, Height = 100, Content = text };
        window.Show();

        // The compositor rejects some uses of animated brushes only when it renders them
        Render();
        text.Text = "Another text with a different width";
        Render();
        window.Content = null;
        Render();
        window.Close();

        void Render()
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        }
    }

    [AvaloniaFact]
    public void MiddleClickTextKeepsTheLineEndingsOfTheFile()
    {
        var editor = new TextEditor { Document = new TextDocument("one\r\ntwo") };

        PrimarySelection.Insert(editor, 3, "\nnew");
        Assert.Equal("one\r\nnew\r\ntwo", editor.Document.Text);
        Assert.Equal(8, editor.CaretOffset);

        PrimarySelection.Insert(editor, 100, "late");
        Assert.Equal("one\r\nnew\r\ntwo", editor.Document.Text);
    }

    private static (Window, TextBox) Show(bool glass)
    {
        var input = new TextBox { Width = 100, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        // Not a plain Window, the style key of the main window differs
        var window = new AdvancedWindow { Width = 600, Height = 400, Content = input };
        var style = new Uri("avares://OneWare.Core/Styles/AdvancedWindow.axaml");
        window.Styles.Add(new StyleInclude(style) { Source = style });
        window.Classes.Set("glass", glass);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, input);
    }
}
