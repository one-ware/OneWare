using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using OneWare.Essentials.Helpers;
using OneWare.MarkdownViewer.Editing;
using OneWare.MarkdownViewer.Preview;
using OneWare.MarkdownViewer.ViewModels;

namespace OneWare.MarkdownViewer.Views;

public partial class MarkdownEditView : UserControl
{
    private MarkdownEditViewModel? _viewModel;
    private MarkdownScrollSync? _scrollSync;
    private bool _isAttached;

    public MarkdownEditView()
    {
        InitializeComponent();
        AddShortcut(BoldButton, Key.B, MarkdownFormat.Bold);
        AddShortcut(ItalicButton, Key.I, MarkdownFormat.Italic);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        Connect();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _isAttached = false;
        Disconnect();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Connect();
    }

    private void AddShortcut(Button button, Key key, MarkdownFormat format)
    {
        var gesture = new KeyGesture(key, PlatformHelper.ControlKey);
        ToolTip.SetTip(button, $"{ToolTip.GetTip(button)} ({gesture.ToString("p", null)})");

        // Handled before the editor, which uses Ctrl+I to indent
        EditorView.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (!gesture.Matches(e) || _viewModel is not { Editor.TextArea.IsKeyboardFocusWithin: true } viewModel ||
                !viewModel.FormatCommand.CanExecute(format)) return;
            viewModel.FormatCommand.Execute(format);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }

    private void Connect()
    {
        Disconnect();
        if (!_isAttached || DataContext is not MarkdownEditViewModel viewModel) return;

        _viewModel = viewModel;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _scrollSync = new MarkdownScrollSync(viewModel.Editor, Preview) { IsEnabled = viewModel.IsSyncScrollEnabled };
    }

    private void Disconnect()
    {
        if (_viewModel != null) _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel = null;
        _scrollSync?.Dispose();
        _scrollSync = null;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MarkdownEditViewModel.IsSyncScrollEnabled):
                if (_scrollSync != null && _viewModel != null)
                    _scrollSync.IsEnabled = _viewModel.IsSyncScrollEnabled;
                break;
            case nameof(MarkdownEditViewModel.ViewModeIndex):
                // A pane that was hidden is aligned once it has a size again
                Dispatcher.UIThread.Post(() => _scrollSync?.Update(), DispatcherPriority.Background);
                break;
        }
    }
}
