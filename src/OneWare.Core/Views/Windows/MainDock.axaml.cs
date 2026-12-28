using System.Reactive.Linq;
using Avalonia.Controls;
using DynamicData.Binding;
using OneWare.Core.ViewModels.Windows;

namespace OneWare.Core.Views.Windows;

public partial class MainDock : UserControl
{
    private IDisposable? _layoutSubscription;

    public MainDock()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        _layoutSubscription?.Dispose();
        _layoutSubscription = (DataContext as MainWindowViewModel)?.WhenValueChanged(x => x.IsCompactLayout)
            .Subscribe(ApplyLayout);
    }

    private void ApplyLayout(bool compact)
    {
        ToolBarHost.Content = compact ? null : new ClassicToolBar { DataContext = DataContext };
        LeftToolWindows.IsActive = compact;
        RightToolWindows.IsActive = compact;
    }
}
