using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using OneWare.Core.Dock;
using OneWare.Core.Services;
using OneWare.Core.ViewModels.Windows;

namespace OneWare.Core.Views.Windows;

/// <summary>
///     Slim icon bar at the window edge that opens and closes the tool windows (compact layout).
///     Tools docked at the bottom are listed at the lower end of the left bar.
/// </summary>
public partial class ToolWindowBar : UserControl
{
    public static readonly StyledProperty<ToolWindowSide> SideProperty =
        AvaloniaProperty.Register<ToolWindowBar, ToolWindowSide>(nameof(Side));

    private MainDockService? _dockService;
    private bool _isActive;

    public ToolWindowBar()
    {
        InitializeComponent();
    }

    public ToolWindowSide Side
    {
        get => GetValue(SideProperty);
        set => SetValue(SideProperty, value);
    }

    public PlacementMode ToolTipPlacement => Side == ToolWindowSide.Right ? PlacementMode.Left : PlacementMode.Right;

    public ObservableCollection<ToolWindowItem> TopItems { get; } = [];
    public ObservableCollection<ToolWindowItem> BottomItems { get; } = [];

    /// <summary>
    ///     An active bar follows the dock layout and is visible as long as it has something to show.
    /// </summary>
    public bool IsActive
    {
        get => _isActive;
        set
        {
            _isActive = value;
            Connect();
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Connect();
    }

    private void Connect()
    {
        if (_dockService != null) _dockService.ToolWindowsChanged -= Refresh;
        _dockService = _isActive ? (DataContext as MainWindowViewModel)?.MainDockService as MainDockService : null;
        if (_dockService != null) _dockService.ToolWindowsChanged += Refresh;
        Refresh();
    }

    private void Refresh()
    {
        if (_dockService is { } service)
        {
            var tools = ToolWindows.Get(service.Layout).ToArray();
            Update(TopItems, tools.Where(x => x.Side == Side), service);
            Update(BottomItems, tools.Where(x => Side == ToolWindowSide.Left && x.Side == ToolWindowSide.Bottom), service);
        }

        IsVisible = _dockService != null && TopItems.Count + BottomItems.Count > 0;
    }

    private static void Update(ObservableCollection<ToolWindowItem> items, IEnumerable<ToolWindowState> states,
        MainDockService service)
    {
        var current = states.ToArray();

        // Keep the buttons while only their state changes, so hover, focus and open menus survive
        if (!items.Select(x => x.Dockable).SequenceEqual(current.Select(x => x.Dockable)))
        {
            items.Clear();
            foreach (var state in current) items.Add(new ToolWindowItem(state.Dockable, service));
        }

        for (var i = 0; i < current.Length; i++) items[i].Update(current[i]);
    }
}
