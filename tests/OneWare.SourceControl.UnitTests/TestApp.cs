using System;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Themes.Simple;
using OneWare.SourceControl.UnitTests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace OneWare.SourceControl.UnitTests;

/// <summary>Application with the OneWare styles for the headless tests of the views.</summary>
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
