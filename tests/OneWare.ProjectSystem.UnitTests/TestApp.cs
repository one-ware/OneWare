using Avalonia;
using Avalonia.Headless;
using OneWare.ProjectSystem.UnitTests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace OneWare.ProjectSystem.UnitTests;

/// <summary>
///     Project entries create icon models from <see cref="Application.Current" /> resources, so a running
///     application is required.
/// </summary>
public class TestApp : Application;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<TestApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
    }
}
