using System.Collections.Specialized;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using DynamicData.Binding;
using OneWare.Output.ViewModels;
using OneWare.Essentials.Helpers;
using OneWare.Essentials.Extensions;

namespace OneWare.Output.Views;

public abstract class OutputBaseView : UserControl
{
    private bool _isAttached;
    private bool _isColorUpdateQueued;
    private TextEditor? _output;
    private bool _stopScroll;

    private CompositeDisposable _subscriptions = new();
    private OutputBaseViewModel? _viewModel;

    protected OutputBaseView()
    {
        this.WhenValueChanged(x => x.DataContext)
            .Subscribe(_ => TryInitialize());
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        TryInitialize();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _isAttached = false;
        Cleanup();
    }

    private void TryInitialize()
    {
        if (!_isAttached)
            return;

        Cleanup();

        _output = this.FindControl<TextEditor>("Output");
        _viewModel = DataContext as OutputBaseViewModel;

        if (_output == null || _viewModel == null)
            return;

        InitializeEditor();
        BindViewModel();
    }

    private void InitializeEditor()
    {
        _output!.Document = _viewModel!.OutputDocument;
        _output.Document.UndoStack.SizeLimit = 0;

        _output.TextArea.TextView.LineTransformers.Clear();

        AddHandler(
            PointerMovedEvent,
            OnPointerMoved,
            RoutingStrategies.Tunnel,
            true);
    }

    private void BindViewModel()
    {
        _viewModel!.WhenValueChanged(x => x.AutoScroll)
            .Throttle(TimeSpan.FromMilliseconds(20))
            .ObserveOn(UiScheduler.Instance)
            .Subscribe(_ => ScrollToEnd())
            .DisposeWith(_subscriptions);

        _viewModel!.OutputDocument.WhenValueChanged(x => x.LineCount)
            .Throttle(TimeSpan.FromMilliseconds(20))
            .ObserveOn(UiScheduler.Instance)
            .Subscribe(_ =>
            {
                UpdateLineColors();
                ScrollToEnd();
            })
            .DisposeWith(_subscriptions);

        _viewModel.LineContexts.CollectionChanged += OnLineContextsChanged;

        UpdateLineColors();
        ScrollToEnd();
    }

    private void OnLineContextsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // A build adds thousands of lines at once, one redraw is enough for them
        if (_isColorUpdateQueued) return;
        _isColorUpdateQueued = true;

        Dispatcher.UIThread.Post(() =>
        {
            _isColorUpdateQueued = false;
            UpdateLineColors();
        }, DispatcherPriority.Background);
    }

    private void UpdateLineColors()
    {
        if (_output == null || _viewModel == null)
            return;

        var transformers = _output.TextArea.TextView.LineTransformers;

        if (!transformers.OfType<LineContextColorizer>().Any())
            transformers.Add(new LineContextColorizer(_viewModel.LineContexts));

        _output.TextArea.TextView.Redraw();
    }

    private void ScrollToEnd()
    {
        if (_output == null || _viewModel == null)
            return;

        if (!_viewModel.AutoScroll || _stopScroll || !IsEffectivelyVisible)
            return;

        _output.ScrollToEnd();
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        _stopScroll =
            e.GetCurrentPoint(null).Properties.IsLeftButtonPressed &&
            _output?.IsPointerOver == true;
    }

    private void Cleanup()
    {
        RemoveHandler(PointerMovedEvent, OnPointerMoved);
        _subscriptions.Dispose();
        _subscriptions = new CompositeDisposable();

        if (_viewModel != null)
            _viewModel.LineContexts.CollectionChanged -= OnLineContextsChanged;

        if (_output != null)
            _output.TextArea.TextView.LineTransformers.Clear();

        _viewModel = null;
        _output = null;
        _stopScroll = false;
    }
}