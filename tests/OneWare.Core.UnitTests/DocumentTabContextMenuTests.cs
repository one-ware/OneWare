using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Threading;
using Dock.Model.Mvvm.Controls;
using NSubstitute;
using OneWare.Essentials.Services;
using OneWare.Essentials.ViewModels;
using Xunit;

namespace OneWare.Core.UnitTests;

public class DocumentTabContextMenuTests
{
    [AvaloniaFact]
    public void CopyPathIsOnlyAvailableForFiles()
    {
        var uri = new Uri("avares://OneWare.Core/Styles/Dock.axaml");
        var styles = new StyleInclude(uri) { Source = uri };
        Assert.True(styles.TryGetResource("DocumentTabStripItemContextMenu", ThemeVariant.Dark, out var resource));
        var menu = Assert.IsType<ContextMenu>(resource);
        var copyPath = menu.Items.OfType<MenuItem>().Single(x => x.Header as string == "Copy Path");

        // All tabs share one menu, so it also has to work after it was open for another kind of document.
        var file = Substitute.ForPartsOf<ExtendedDocument>("/project/file.txt", Substitute.For<IFileIconService>(),
            Substitute.For<IProjectExplorerService>(), Substitute.For<IMainDockService>(),
            Substitute.For<IWindowService>());

        foreach (var document in new Document[] { new() { Title = "Welcome" }, file, new() { Title = "Welcome" } })
        {
            var tab = new Border { DataContext = document, ContextMenu = menu };
            var window = new Window { Width = 200, Height = 200, Content = tab };
            window.Show();

            menu.Open(tab);
            Dispatcher.UIThread.RunJobs();

            var isFile = document == file;
            Assert.True(menu.IsOpen);
            Assert.Equal(isFile, copyPath.IsVisible);
            Assert.Same(isFile ? file : null, copyPath.CommandParameter);

            menu.Close();
            tab.ContextMenu = null;
            window.Close();
        }
    }
}
