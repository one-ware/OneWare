using System.Reactive.Subjects;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using OneWare.Essentials.Controls;
using OneWare.Essentials.Models;
using Xunit;

namespace OneWare.ProjectExplorer.UnitTests;

public class LayeredIconPresenterTests
{
    private static IImage CreateImage()
    {
        return new DrawingImage(new GeometryDrawing
        {
            Brush = Brushes.Red,
            Geometry = new RectangleGeometry(new Rect(0, 0, 16, 16))
        });
    }

    private static (Window Window, LayeredIconPresenter Presenter) Show(IconModel? icon)
    {
        var presenter = new LayeredIconPresenter { Width = 16, Height = 16, Value = icon };
        var window = new Window { Width = 100, Height = 100, Content = presenter };
        window.Show();
        window.UpdateLayout();
        return (window, presenter);
    }

    [AvaloniaFact]
    public void IconSetAfterLayoutWithoutIcon_IsArranged()
    {
        // Happens when a recycled tree row is laid out before it gets its new node
        var (window, presenter) = Show(null);

        presenter.Value = new IconModel { Icon = CreateImage() };
        window.UpdateLayout();

        Assert.Equal(new Size(16, 16), presenter.Bounds.Size);
        window.Close();
    }

    [AvaloniaFact]
    public void IconLoadedAfterLayout_IsArranged()
    {
        var source = new BehaviorSubject<IImage?>(null);
        var (window, presenter) = Show(new IconModel { IconObservable = source });

        source.OnNext(CreateImage());
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        Assert.Equal(new Size(16, 16), presenter.Bounds.Size);
        window.Close();
    }
}
