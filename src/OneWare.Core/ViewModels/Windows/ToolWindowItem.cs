using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Core;
using OneWare.Core.Dock;
using OneWare.Core.Services;
using OneWare.Essentials.Enums;
using OneWare.Essentials.ViewModels;

namespace OneWare.Core.ViewModels.Windows;

/// <summary>
///     Button of a tool window in the <see cref="Views.Windows.ToolWindowBar" />.
/// </summary>
public class ToolWindowItem : ObservableObject
{
    private bool _isFocused;
    private bool _isOpen;

    public ToolWindowItem(IDockable dockable, MainDockService dockService)
    {
        Dockable = dockable;
        ToggleCommand = new RelayCommand(() => dockService.ToggleToolWindow(dockable));
        MoveLeftCommand = new RelayCommand(() => dockService.MoveToolWindow(dockable, DockShowLocation.Left));
        MoveRightCommand = new RelayCommand(() => dockService.MoveToolWindow(dockable, DockShowLocation.Right));
        MoveBottomCommand = new RelayCommand(() => dockService.MoveToolWindow(dockable, DockShowLocation.Bottom));
        FloatCommand = new RelayCommand(() => dockService.FloatToolWindow(dockable), () => dockable.CanFloat);
        CloseCommand = new RelayCommand(() => dockService.CloseDockable(dockable), () => dockable.CanClose);
    }

    public IDockable Dockable { get; }

    public IExtendedTool? Tool => Dockable as IExtendedTool;

    public string Initial => string.IsNullOrEmpty(Dockable.Title) ? "?" : Dockable.Title[..1].ToUpperInvariant();

    public bool IsOpen
    {
        get => _isOpen;
        private set => SetProperty(ref _isOpen, value);
    }

    public bool IsFocused
    {
        get => _isFocused;
        private set => SetProperty(ref _isFocused, value);
    }

    public RelayCommand ToggleCommand { get; }
    public RelayCommand MoveLeftCommand { get; }
    public RelayCommand MoveRightCommand { get; }
    public RelayCommand MoveBottomCommand { get; }
    public RelayCommand FloatCommand { get; }
    public RelayCommand CloseCommand { get; }

    public void Update(ToolWindowState state)
    {
        IsOpen = state.IsOpen;
        IsFocused = state.IsFocused;
    }
}
