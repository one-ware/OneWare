using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Dock.Avalonia.Controls;
using Dock.Model.Controls;
using Dock.Model.Mvvm.Controls;
using OneWare.Essentials.Extensions;
using OneWare.Essentials.Helpers;
using OneWare.Essentials.Services;
using OneWare.Essentials.ViewModels;

namespace OneWare.Essentials.Controls;

public class AdvancedHostWindow : HostWindow
{
    private readonly IMainDockService _mainDockService;
    private bool _cancelClose = true;
    private WindowState _lastWindowState = WindowState.Normal;

    public AdvancedHostWindow(IMainDockService mainDockService)
    {
        _mainDockService = mainDockService;

        KeyDown += (s, args) =>
        {
            if (args.Key == Key.F11)
            {
                if (WindowState == WindowState.FullScreen)
                    WindowState = _lastWindowState;
                else
                    WindowState = WindowState.FullScreen;
            }
            else if (args.Key == Key.Escape && WindowState == WindowState.FullScreen)
            {
                WindowState = _lastWindowState;
            }
        };
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != WindowStateProperty) return;

        // Also reached with the caption button, not only with F11
        var isFullScreen = change.GetNewValue<WindowState>() == WindowState.FullScreen;
        if (isFullScreen) _lastWindowState = change.GetOldValue<WindowState>();
        Classes.Set("FullScreen", isFullScreen);
    }

    protected override Type StyleKeyOverride => typeof(HostWindow);

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (DataContext is IRootDock dock)
            if (dock.VisibleDockables is { Count: > 0 } &&
                dock.VisibleDockables[0] is DocumentDock tool)
            {
                var docs = _mainDockService.OpenFiles
                    .Where(x => tool.VisibleDockables != null && tool.VisibleDockables.Contains(x.Value)).ToArray();

                var unsaved = docs.Where(x => x.Value is { IsDirty: true })
                    .Select(x => x.Value)
                    .ToList();

                if (unsaved.Any() && _cancelClose)
                {
                    e.Cancel = true;
                    Activate();
                    _ = TrySafeFilesAsync(unsaved);
                }
                else
                {
                    foreach (var i in docs)
                        _ = _mainDockService.CloseFileAsync(i.Value.FullPath);
                }
            }
    }

    private async Task TrySafeFilesAsync(List<IExtendedDocument> unsavedFiles)
    {
        var close = await WindowHelper.HandleUnsavedFilesAsync(unsavedFiles, this);
        if (close)
        {
            _cancelClose = false;
            foreach (var file in unsavedFiles)
                _mainDockService.UnregisterOpenFile(file.FullPath);

            Dispatcher.UIThread.Post(Close);
        }
    }
}
