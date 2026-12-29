using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using ColorDocument.Avalonia.DocumentElements;
using ColorTextBlock.Avalonia;
using MarkdownPreview = OneWare.Essentials.Controls.MarkdownViewer;

namespace OneWare.MarkdownViewer.Preview;

/// <summary>
///     Keeps the editor and the preview at the same place of the document. The pane the user works in leads and the
///     other one follows, so the two never move each other back and forth. Requires a virtualized preview. The position of
///     its blocks is only known around the visible part, so panes are aligned by block instead of by scroll offset.
/// </summary>
public sealed class MarkdownScrollSync : IDisposable
{
    private const string DocumentClass = "Markdown_Avalonia_MarkdownViewer";

    private const int MaximumCorrections = 5;

    private readonly TextEditor _editor;
    private readonly MarkdownPreview _preview;
    private ScrollViewer? _previewScrollViewer;
    private bool _isEnabled;
    private bool _previewLeads;

    private bool _isUpdating;
    private int _corrections;

    // Shown blocks with their source line, valid for one rendered document
    private ItemsControl? _document;
    private IReadOnlyList<(int Line, int Index)> _blocks = [];

    public MarkdownScrollSync(TextEditor editor, MarkdownPreview preview)
    {
        _editor = editor;
        _preview = preview;

        foreach (var pane in new Control[] { editor, preview })
        {
            pane.AddHandler(InputElement.PointerWheelChangedEvent, OnUserInput, RoutingStrategies.Tunnel, true);
            pane.AddHandler(InputElement.PointerPressedEvent, OnUserInput, RoutingStrategies.Tunnel, true);
            pane.AddHandler(InputElement.KeyDownEvent, OnUserInput, RoutingStrategies.Tunnel, true);
            pane.AddHandler(InputElement.GotFocusEvent, OnUserInput, RoutingStrategies.Bubble, true);
        }

        _editor.TextArea.TextView.ScrollOffsetChanged += OnEditorScrolled;
        _editor.TextArea.Caret.PositionChanged += OnCaretMoved;
        _preview.LayoutUpdated += OnPreviewLayoutUpdated;
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            _isEnabled = value;
            Update();
        }
    }

    /// <summary>Moves the following pane to the place shown by the leading one.</summary>
    public void Update()
    {
        if (!IsEnabled || _previewScrollViewer is not { } viewer || !_editor.IsEffectivelyVisible ||
            !_preview.IsEffectivelyVisible || _editor.Document == null || _editor.ViewportHeight <= 0 ||
            viewer.Viewport.Height <= 0) return;

        // Making a block visible raises scroll events in between
        if (_isUpdating) return;
        _isUpdating = true;
        try
        {
            UpdateBlocks(viewer);
            if (_document is not { ItemCount: > 0 } document) return;

            if (_previewLeads) MoveEditor(viewer, document);
            else MovePreview(viewer, document);
        }
        finally
        {
            _isUpdating = false;
        }
    }

    public void Dispose()
    {
        foreach (var pane in new Control[] { _editor, _preview })
        {
            pane.RemoveHandler(InputElement.PointerWheelChangedEvent, OnUserInput);
            pane.RemoveHandler(InputElement.PointerPressedEvent, OnUserInput);
            pane.RemoveHandler(InputElement.KeyDownEvent, OnUserInput);
            pane.RemoveHandler(InputElement.GotFocusEvent, OnUserInput);
        }

        _editor.TextArea.TextView.ScrollOffsetChanged -= OnEditorScrolled;
        _editor.TextArea.Caret.PositionChanged -= OnCaretMoved;
        _preview.LayoutUpdated -= OnPreviewLayoutUpdated;
        if (_previewScrollViewer != null) _previewScrollViewer.ScrollChanged -= OnPreviewScrolled;
    }

    private void OnUserInput(object? sender, RoutedEventArgs e)
    {
        _previewLeads = ReferenceEquals(sender, _preview);
    }

    private void OnCaretMoved(object? sender, EventArgs e)
    {
        // Also covers jumping to a line from elsewhere. Following the preview never moves the caret.
        _previewLeads = false;
    }

    private void OnEditorScrolled(object? sender, EventArgs e)
    {
        if (!_previewLeads) Update();
    }

    private void OnPreviewLayoutUpdated(object? sender, EventArgs e)
    {
        // The scroll viewer exists once the template of the preview is applied
        _previewScrollViewer = _preview.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        if (_previewScrollViewer == null) return;

        _preview.LayoutUpdated -= OnPreviewLayoutUpdated;
        _previewScrollViewer.ScrollChanged += OnPreviewScrolled;
        Update();
    }

    private void OnPreviewScrolled(object? sender, ScrollChangedEventArgs e)
    {
        // Code blocks in the document have scroll viewers of their own
        if (!ReferenceEquals(e.Source, _previewScrollViewer)) return;

        // The user scrolled the preview
        if (_previewLeads)
        {
            Update();
            return;
        }

        // Moving the preview shows other blocks, which can shift the estimated position of the ones around them. Usually
        // settles right away, the limit makes sure that it always ends.
        if (_corrections >= MaximumCorrections) return;
        if (_corrections++ == 0) Dispatcher.UIThread.Post(() => _corrections = 0, DispatcherPriority.Background);
        Update();
    }

    private void MoveEditor(ScrollViewer viewer, ItemsControl document)
    {
        var maximum = viewer.Extent.Height - viewer.Viewport.Height;
        var editorMaximum = _editor.ExtentHeight - _editor.ViewportHeight;
        if (maximum <= 0 || editorMaximum <= 0) return;

        foreach (var container in document.GetRealizedContainers())
        {
            // The block at the top of the preview
            var index = document.IndexFromContainer(container);
            if (GetBlockBounds(viewer, document, container, index) is not var (top, height)) continue;
            if (top > 0 || top + height <= 0) continue;

            var position = index - top / height;
            var offset = ScrollMap.AlignEnd(CreateMap(document).ToEditor(position), editorMaximum, viewer.Offset.Y,
                maximum, viewer.Viewport.Height);
            if (Math.Abs(offset - _editor.VerticalOffset) >= 1) _editor.ScrollToVerticalOffset(offset);
            return;
        }
    }

    private void MovePreview(ScrollViewer viewer, ItemsControl document)
    {
        var maximum = _editor.ExtentHeight - _editor.ViewportHeight;
        if (maximum <= 0) return;

        var position = CreateMap(document).ToPreview(_editor.VerticalOffset);
        var index = Math.Min((int)position, document.ItemCount - 1);

        // Blocks far away have no position until they are shown
        if (document.ContainerFromIndex(index) == null) document.ScrollIntoView(index);
        if (document.ContainerFromIndex(index) is not { } container ||
            GetBlockBounds(viewer, document, container, index) is not var (top, height)) return;

        var target = viewer.Offset.Y + top + (position - index) * height;
        var offset = ScrollMap.AlignEnd(target, viewer.Extent.Height - viewer.Viewport.Height,
            _editor.VerticalOffset, maximum, _editor.ViewportHeight);
        if (Math.Abs(offset - viewer.Offset.Y) >= 1) viewer.Offset = viewer.Offset.WithY(offset);
    }

    /// <summary>
    /// The position of a block in the preview. The first one includes the margin of the document above it, so both sides
    /// reach the start together.
    /// </summary>
    private static (double Top, double Height)? GetBlockBounds(ScrollViewer viewer, ItemsControl document,
        Control container, int index)
    {
        if (container.TranslatePoint(default, viewer) is not { } position) return null;

        var margin = index == 0 ? document.Margin.Top : 0;
        return (position.Y - margin, container.Bounds.Height + margin);
    }

    private ScrollMap CreateMap(ItemsControl document)
    {
        var textView = _editor.TextArea.TextView;
        var lineCount = _editor.Document.LineCount;
        var anchors = _blocks.Where(x => x.Line <= lineCount)
            .Select(x => (textView.GetVisualTopByDocumentLine(x.Line), (double)x.Index));

        // Without the empty space that can be scrolled to below the last line
        return new ScrollMap(textView.GetVisualTopByDocumentLine(lineCount) + textView.DefaultLineHeight,
            document.ItemCount, anchors);
    }

    private void UpdateBlocks(ScrollViewer viewer)
    {
        var document = viewer.GetVisualDescendants().OfType<ItemsControl>()
            .FirstOrDefault(x => x.Classes.Contains(DocumentClass));
        if (ReferenceEquals(document, _document)) return;

        _document = document;
        _blocks = document == null
            ? []
            : MarkdownBlocks.Match(MarkdownBlocks.Parse(_preview.Markdown ?? string.Empty),
                document.Items.Select(x => x is HeaderElement { Control: CTextBlock heading } ? heading.Text : null)
                    .ToArray());
    }
}
