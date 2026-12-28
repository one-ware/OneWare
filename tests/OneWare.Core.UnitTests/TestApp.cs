using Avalonia;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Themes.Simple;
using OneWare.Core.UnitTests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace OneWare.Core.UnitTests;

public class TestApp : Application
{
    public override void Initialize()
    {
        var theme = new Uri("avares://OneWare.Essentials/Styles/OneWareTheme.axaml");
        Styles.Add(new SimpleTheme());
        Styles.Add(new StyleInclude(theme) { Source = theme });
    }
}

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<TestApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
    }
}
