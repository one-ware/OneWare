using System.Reactive.Disposables;
using Avalonia.Media.Imaging;
using Avalonia.Input.Platform;
using System.Reactive.Linq;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using ColorTextBlock.Avalonia;
using OneWare.Chat.ViewModels;
using OneWare.Chat.ViewModels.ChatMessages;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;
using OneWare.Essentials.Extensions;

namespace OneWare.Chat.Views;

public partial class ChatView : UserControl
{
    private CompositeDisposable _disposables = new();
    private string _contextMenuSelection = string.Empty;
    private string _contextMenuMessage = string.Empty;
    
    public ChatView()
    {
        InitializeComponent();

        // Handle Enter shortcuts on the tunnel so they win over the TextBox's own newline handling.
        CommandBox.AddHandler(KeyDownEvent, OnCommandBoxKeyDown, RoutingStrategies.Tunnel);

        CommandBox.GetObservable(TextBox.TextProperty).Subscribe(text =>
        {
            // Typing ends prompt history navigation; the text the history put in does not.
            if (!string.Equals(text, _historyText, StringComparison.Ordinal)) _chatViewModel?.PromptHistory.Reset();
            UpdateMentionPopup();
        });
        CommandBox.GetObservable(TextBox.CaretIndexProperty).Subscribe(_ => UpdateMentionPopup());
        MentionList.Tapped += (_, _) => AcceptMention();

        ScrollViewer.ScrollChanged += OnMessagesScrollChanged;

        // Selecting a chat in the overview opens it. A right click would select it too and close the overview
        // before its context menu (Rename...) shows, so right presses do not select; the menu still opens.
        OverviewList.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(OverviewList).Properties.IsRightButtonPressed) e.Handled = true;
        }, RoutingStrategies.Tunnel);

        // Tunnel so the message under the pointer is known before the flyout opens.
        ItemsControl.AddHandler(ContextRequestedEvent, OnMessagesContextRequested, RoutingStrategies.Tunnel);
    }

    // Whether the conversation follows its end. Content that grows after it was added (a tool block that
    // expands, streamed terminal output, items realized by virtualization) keeps the end in view, unless the
    // user scrolled away from it.
    private bool _followEnd = true;
    private const double FollowEndTolerance = 24;

    private void OnMessagesScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentDelta.Y != 0 || e.ViewportDelta.Y != 0)
        {
            if (_followEnd) ScrollViewer.ScrollToEnd();
            return;
        }

        if (e.OffsetDelta.Y != 0)
            SetFollowEnd(ScrollViewer.Offset.Y >=
                         ScrollViewer.Extent.Height - ScrollViewer.Viewport.Height - FollowEndTolerance);
    }

    private void SetFollowEnd(bool value)
    {
        _followEnd = value;
        JumpToEndButton.IsVisible = !value;
    }

    private void OnJumpToEndClick(object? sender, RoutedEventArgs e) => ScrollToEndDeferred();

    private void OnRenameOverviewItemClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as StyledElement)?.DataContext is ChatOverviewItem item)
            _chatViewModel?.RenameChatCommand.Execute(item);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // Scroll to the latest message when the view first becomes visible.
        ScrollToEndDeferred();
    }

    private ChatViewModel? _chatViewModel;
    private ChatSessionViewModel? _observedTab;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_chatViewModel != null) _chatViewModel.PropertyChanged -= OnChatViewModelPropertyChanged;
        _chatViewModel = DataContext as ChatViewModel;
        if (_chatViewModel != null) _chatViewModel.PropertyChanged += OnChatViewModelPropertyChanged;

        ObserveTab(_chatViewModel?.CurrentSession);
    }

    private void OnChatViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChatViewModel.CurrentSession)) ObserveTab(_chatViewModel?.CurrentSession);
    }

    /// <summary>Follows the new content of the shown chat and scrolls to its end when switching chats.</summary>
    private void ObserveTab(ChatSessionViewModel? tab)
    {
        if (ReferenceEquals(tab, _observedTab)) return;

        _disposables.Dispose();
        _disposables = new CompositeDisposable();
        _observedTab = tab;

        ScrollToEndDeferred();

        if (tab == null) return;

        // Updates of the agent only follow the end while it is in view, so reading further up is not interrupted.
        // Sending a message or loading a chat always shows the end.
        Observable.FromEventPattern(tab, nameof(tab.ContentAdded))
            .Subscribe(_ =>
            {
                if (_followEnd) ScrollToEndDeferred();
            })
            .DisposeWith(_disposables);

        Observable.FromEventPattern(tab, nameof(tab.ScrollToEndRequested))
            .Subscribe(_ => ScrollToEndDeferred())
            .DisposeWith(_disposables);
    }

    private void ScrollToEndDeferred()
    {
        // Defer so the scroll happens after the new content has been measured/arranged.
        SetFollowEnd(true);
        Dispatcher.UIThread.Post(() => ScrollViewer.ScrollToEnd(), DispatcherPriority.Background);
    }

    // The text the prompt history put into the input, to tell it apart from the user typing.
    private string? _historyText;

    /// <summary>
    /// Up and Down recall sent prompts, like in a shell, while the caret is on the first or last line of the input.
    /// </summary>
    private bool HandleHistoryKey(KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down) || e.KeyModifiers != KeyModifiers.None) return false;
        if (_chatViewModel?.PromptHistory is not { } history) return false;

        var text = CommandBox.Text ?? string.Empty;
        var caret = Math.Clamp(CommandBox.CaretIndex, 0, text.Length);

        string recalled;
        if (e.Key == Key.Up)
        {
            if (text.AsSpan(0, caret).Contains('\n')) return false;
            if (!history.TryPrevious(text, out recalled)) return false;
        }
        else
        {
            if (text.IndexOf('\n', caret) >= 0) return false;
            if (!history.TryNext(out recalled)) return false;
        }

        e.Handled = true;
        _historyText = recalled;
        CommandBox.Text = recalled;
        CommandBox.CaretIndex = recalled.Length;
        return true;
    }

    private void OnCommandBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (MentionPopup.IsOpen && HandleMentionKey(e)) return;
        if (HandleHistoryKey(e)) return;

        if (e.Key is not (Key.Enter or Key.Return or Key.V)) return;
        if ((DataContext as ChatViewModel)?.ComposerSession is not { } vm) return;

        // --- Ctrl+V / Cmd+V: try image paste first ---
        if (e.Key == Key.V && IsPasteModifier(e.KeyModifiers)
            && vm.Service is IChatService chatService)
        {
            // Mark as handled immediately (synchronously) to prevent the TextBox from
            // processing the keystroke before our async clipboard check completes.
            e.Handled = true;
            _ = HandleClipboardPasteAsync(chatService);
            return;
        }

        if (e.Key is not (Key.Enter or Key.Return)) return;

        var modifiers = e.KeyModifiers;

        // Shift+Enter inserts a newline — let the TextBox handle it.
        if (modifiers.HasFlag(KeyModifiers.Shift)) return;

        // Ctrl+Enter steers, Alt+Enter queues (both only while the agent is busy).
        if (modifiers.HasFlag(KeyModifiers.Control))
        {
            Execute(vm.SteerCommand, e);
            return;
        }

        if (modifiers.HasFlag(KeyModifiers.Alt))
        {
            Execute(vm.QueueCommand, e);
            return;
        }

        // Plain Enter: steer while busy, otherwise start a new turn.
        Execute(vm.IsBusy ? vm.SteerCommand : vm.SendCommand, e);
    }

    /// <summary>
    /// Paste is Ctrl+V on Windows/Linux and Cmd+V (Meta) on macOS. Ctrl+V is accepted on every platform.
    /// </summary>
    internal static bool IsPasteModifier(KeyModifiers modifiers)
    {
        if ((modifiers & (KeyModifiers.Shift | KeyModifiers.Alt)) != 0) return false;
        return (modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
    }

    private async Task HandleClipboardPasteAsync(IChatService chatService)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null) return;

        if (await TryPasteEncodedImageAsync(clipboard, chatService)) return;
        if (await TryPasteBitmapAsync(clipboard, chatService)) return;

        // No image (or service doesn't support it): fall back to pasting text.
        await FallbackTextPasteAsync();
    }

    /// <summary>
    /// Attaches PNG/JPEG bytes as they are when the clipboard exposes them under a well-known format name.
    /// </summary>
    private static async Task<bool> TryPasteEncodedImageAsync(Avalonia.Input.Platform.IClipboard clipboard,
        IChatService chatService)
    {
        try
        {
            using var data = await clipboard.TryGetDataAsync();
            if (data == null) return false;

            var imageFormat = data.Formats.FirstOrDefault(f =>
                string.Equals(f.Identifier, "PNG", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(f.Identifier, "image/png", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(f.Identifier, "image/jpeg", StringComparison.OrdinalIgnoreCase));

            if (imageFormat == null) return false;

            byte[]? bytes = null;
            foreach (var item in data.Items)
            {
                if (!item.Formats.Contains(imageFormat)) continue;
                if (await item.TryGetRawAsync(imageFormat) is byte[] { Length: > 0 } raw)
                {
                    bytes = raw;
                    break;
                }
            }

            if (bytes == null) return false;

            var isJpeg = imageFormat.Identifier.Equals("image/jpeg", StringComparison.OrdinalIgnoreCase);
            return chatService.TryAddImageAttachment(bytes, isJpeg ? "image/jpeg" : "image/png",
                isJpeg ? "image.jpg" : "image.png");
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Attaches any image the platform can decode (e.g. macOS PNG/TIFF pasteboard types), re-encoded as PNG.
    /// </summary>
    private static async Task<bool> TryPasteBitmapAsync(Avalonia.Input.Platform.IClipboard clipboard,
        IChatService chatService)
    {
        try
        {
            using var data = await clipboard.TryGetDataAsync();
            if (data == null) return false;

            using var bitmap = await data.TryGetBitmapAsync();
            if (bitmap == null) return false;

            using var stream = new MemoryStream();
            bitmap.Save(stream, PngBitmapEncoderOptions.Default);
            if (stream.Length == 0) return false;

            return chatService.TryAddImageAttachment(stream.ToArray(), "image/png", "image.png");
        }
        catch
        {
            return false;
        }
    }

    private async Task FallbackTextPasteAsync()
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null) return;

        try
        {
            var text = await clipboard.TryGetTextAsync();
            if (string.IsNullOrEmpty(text)) return;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                var start = Math.Min(CommandBox.SelectionStart, CommandBox.SelectionEnd);
                var end = Math.Max(CommandBox.SelectionStart, CommandBox.SelectionEnd);
                var current = CommandBox.Text ?? string.Empty;
                CommandBox.Text = current.Remove(start, end - start).Insert(start, text);
                CommandBox.CaretIndex = start + text.Length;
                CommandBox.SelectionStart = CommandBox.SelectionEnd = CommandBox.CaretIndex;
            });
        }
        catch
        {
            // Best-effort; ignore clipboard errors.
        }
    }

    private static void Execute(System.Windows.Input.ICommand command, KeyEventArgs e)
    {
        e.Handled = true;
        if (command.CanExecute(null))
        {
            command.Execute(null);
        }
    }

    private void OnMessagesContextFlyoutOpening(object? sender, EventArgs e)
    {
        // The selection is captured while the flyout opens: a right click outside an existing selection
        // collapses it (SelectableTextBlock does this after the context menu was requested), so reading
        // it again when the menu item is clicked can come up empty.
        _contextMenuSelection = GetSelectedMessageText();

        if (sender is not MenuFlyout flyout) return;
        if (flyout.Items.Count > 0 && flyout.Items[0] is MenuItem copyItem)
            copyItem.IsEnabled = _contextMenuSelection.Length > 0;
        if (flyout.Items.Count > 1 && flyout.Items[1] is MenuItem copyMessageItem)
            copyMessageItem.IsEnabled = _contextMenuMessage.Length > 0;
    }

    private void OnMessagesContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        _contextMenuMessage = string.Empty;

        for (var visual = e.Source as Visual; visual != null && visual != ItemsControl; visual = visual.GetVisualParent())
        {
            var text = (visual as StyledElement)?.DataContext switch
            {
                ChatMessageAssistantViewModel assistant => assistant.Content,
                ChatMessageUserViewModel user => user.Message,
                _ => null
            };
            if (text == null) continue;

            _contextMenuMessage = text;
            return;
        }
    }

    private void OnCopyMessageClick(object? sender, RoutedEventArgs e)
    {
        if (_contextMenuMessage.Length == 0) return;

        TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(_contextMenuMessage);
    }

    private void OnCopySelectionClick(object? sender, RoutedEventArgs e)
    {
        if (_contextMenuSelection.Length == 0) return;

        TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(_contextMenuSelection);
    }

    /// <summary>
    /// Collects the selected text of the conversation. Messages are rendered by different controls
    /// (markdown, selectable text blocks and code editors), each keeping its own selection, so the
    /// selections of all realized message controls are concatenated in visual order.
    /// </summary>
    private string GetSelectedMessageText()
    {
        var builder = new StringBuilder();

        foreach (var visual in ItemsControl.GetVisualDescendants())
        {
            var selection = visual switch
            {
                SelectableTextBlock selectableTextBlock => selectableTextBlock.SelectedText,
                CTextBlock colorTextBlock => colorTextBlock.GetSelectedText(),
                TextEditor { SelectionLength: > 0 } textEditor => textEditor.SelectedText,
                _ => null
            };

            if (string.IsNullOrEmpty(selection)) continue;

            if (builder.Length > 0) builder.Append('\n');
            builder.Append(selection);
        }

        return builder.ToString();
    }

    // ── @mentions ─────────────────────────────────────────────────────────────

    private IChatServiceWithMentions? _mentionService;
    private IReadOnlyList<ChatMentionCandidate> _mentionCandidates = [];
    private CancellationTokenSource? _mentionCts;

    // Position of the "@" the suggestions are for, and of one the user dismissed or completed.
    private int _mentionStart = -1;
    private int _dismissedMentionStart = -1;

    private IChatServiceWithMentions? MentionService =>
        (DataContext as ChatViewModel)?.ComposerSession?.Service as IChatServiceWithMentions;

    private void UpdateMentionPopup()
    {
        var service = MentionService;
        if (service == null ||
            !ChatMentionQuery.TryFind(CommandBox.Text, CommandBox.CaretIndex, out var start, out var query))
        {
            _mentionStart = -1;
            _dismissedMentionStart = -1;
            MentionPopup.IsOpen = false;
            return;
        }

        if (start == _dismissedMentionStart)
        {
            MentionPopup.IsOpen = false;
            return;
        }

        if (start != _mentionStart || !ReferenceEquals(service, _mentionService))
        {
            // A new "@": ask the service once, then filter locally while the user types.
            _mentionStart = start;
            _mentionService = service;
            _mentionCandidates = [];
            MentionPopup.IsOpen = false;
            _ = LoadMentionCandidatesAsync(service);
            return;
        }

        ShowMentions(query);
    }

    private async Task LoadMentionCandidatesAsync(IChatServiceWithMentions service)
    {
        _mentionCts?.Cancel();
        var cts = _mentionCts = new CancellationTokenSource();

        IReadOnlyList<ChatMentionCandidate> candidates;
        try
        {
            candidates = await service.GetMentionCandidatesAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (cts.IsCancellationRequested || !ReferenceEquals(service, _mentionService)) return;

        _mentionCandidates = candidates;
        if (ChatMentionQuery.TryFind(CommandBox.Text, CommandBox.CaretIndex, out var start, out var query) &&
            start == _mentionStart && start != _dismissedMentionStart)
            ShowMentions(query);
    }

    private void ShowMentions(string query)
    {
        var matches = ChatMentionQuery.Filter(_mentionCandidates, query);
        if (matches.Count == 0)
        {
            MentionPopup.IsOpen = false;
            return;
        }

        MentionList.ItemsSource = matches;
        MentionList.SelectedIndex = 0;
        MentionPopup.IsOpen = true;
    }

    private bool HandleMentionKey(KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None) return false;

        var count = MentionList.ItemCount;
        switch (e.Key)
        {
            case Key.Down:
                MentionList.SelectedIndex = (MentionList.SelectedIndex + 1) % count;
                break;
            case Key.Up:
                MentionList.SelectedIndex = (MentionList.SelectedIndex - 1 + count) % count;
                break;
            case Key.Enter or Key.Return or Key.Tab:
                AcceptMention();
                break;
            case Key.Escape:
                _dismissedMentionStart = _mentionStart;
                MentionPopup.IsOpen = false;
                break;
            default:
                return false;
        }

        MentionList.ScrollIntoView(MentionList.SelectedIndex);
        e.Handled = true;
        return true;
    }

    private void AcceptMention()
    {
        var service = MentionService;
        var text = CommandBox.Text ?? string.Empty;
        var caret = CommandBox.CaretIndex;
        if (service == null || MentionList.SelectedItem is not ChatMentionCandidate candidate ||
            !ChatMentionQuery.TryFind(text, caret, out var start, out _))
        {
            MentionPopup.IsOpen = false;
            return;
        }

        // Keep the list closed for this mention: the inserted name can match other candidates.
        _dismissedMentionStart = start;
        MentionPopup.IsOpen = false;

        CommandBox.Text = ChatMentionQuery.Insert(text, start, caret, candidate, out var newCaret);
        CommandBox.CaretIndex = newCaret;
        service.AddMention(candidate);
        CommandBox.Focus();
    }
}
