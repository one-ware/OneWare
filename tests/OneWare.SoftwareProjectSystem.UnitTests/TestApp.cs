using Avalonia;
using Avalonia.Headless;
using OneWare.SoftwareProjectSystem.UnitTests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace OneWare.SoftwareProjectSystem.UnitTests;

public class TestApp : Application;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<TestApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
