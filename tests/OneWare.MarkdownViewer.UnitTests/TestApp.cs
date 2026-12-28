using Avalonia;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Themes.Simple;
using OneWare.MarkdownViewer.UnitTests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace OneWare.MarkdownViewer.UnitTests;

/// <summary>Application with the OneWare styles for the headless tests of the views.</summary>
public class TestApp : Application
{
    public override void Initialize()
    {
        Styles.Add(new SimpleTheme());
        foreach (var style in new[]
                 {
                     "avares://AvaloniaEdit/Themes/Simple/AvaloniaEdit.xaml",
                     "avares://OneWare.Essentials/Styles/OneWareTheme.axaml",
                     "avares://OneWare.Core/Styles/MarkdownViewer.axaml"
                 })
            Styles.Add(new StyleInclude(new Uri(style)) { Source = new Uri(style) });
    }
}

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<TestApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
    }
}
