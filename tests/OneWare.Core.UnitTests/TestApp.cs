using Avalonia;
using Avalonia.Headless;
using OneWare.Core.UnitTests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace OneWare.Core.UnitTests;

public class TestApp : Application;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<TestApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
    }
}
