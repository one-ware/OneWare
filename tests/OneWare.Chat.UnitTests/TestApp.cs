using Avalonia;
using Avalonia.Headless;
using Avalonia.Themes.Simple;
using OneWare.Chat.UnitTests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace OneWare.Chat.UnitTests;

/// <summary>Minimal application for the headless tests of the chat input.</summary>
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
