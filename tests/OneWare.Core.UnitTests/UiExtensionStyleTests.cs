using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OneWare.Essentials.Controls;
using OneWare.Essentials.Models;
using Xunit;

namespace OneWare.Core.UnitTests;

public class UiExtensionStyleTests
{
    [AvaloniaFact]
    public void ExtensionsInTheStatusBarGetItsStyles()
    {
        var source = new Uri("avares://OneWare.Essentials/Controls/UiExtensionCollection.axaml");
        var extensions = new ObservableCollection<OneWareUiExtension>
        {
            new(_ => new UserControl { Content = new Button { Content = "Extension" } })
        };
        var collection = new UiExtensionCollection();
        collection.Bind(UiExtensionCollection.ExtensionsProperty, new Binding("."));
        var window = new Window
        {
            DataContext = extensions,
            Content = new Border { Classes = { "statusbar" }, Child = collection }
        };
        window.Styles.Add(new StyleInclude(source) { Source = source });
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var button = window.GetVisualDescendants().OfType<Button>().Single();
        Assert.Equal(20, button.Height);
        Assert.Equal(window.FindResource(window.ActualThemeVariant, "ThemeForegroundLowBrush"), button.Foreground);

        window.Close();
    }
}
