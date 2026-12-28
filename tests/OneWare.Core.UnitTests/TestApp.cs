using Avalonia;
using Avalonia.Headless;
using Avalonia.Themes.Simple;
using OneWare.Core.UnitTests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace OneWare.Core.UnitTests;

public class TestApp : Application
{
    public override void Initialize()
    {
        Styles.Add(new SimpleTheme());
    }
}

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<TestApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
    }
}
