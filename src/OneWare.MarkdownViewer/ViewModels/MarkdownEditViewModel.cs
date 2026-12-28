using System.ComponentModel;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using OneWare.Core.Services;
using OneWare.Core.ViewModels.DockViews;
using OneWare.Essentials.LanguageService;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;
using OneWare.Essentials.Extensions;
using OneWare.MarkdownViewer.Editing;

namespace OneWare.MarkdownViewer.ViewModels;

/// <summary>
///     An <see cref="EditViewModel" /> for markdown files that adds a live preview pane.
///     The editor and the preview can be toggled independently to allow editor-only,
///     preview-only or split-screen layouts.
/// </summary>
public class MarkdownEditViewModel : EditViewModel
{
    public const string ViewModeSettingKey = "MarkdownViewer_ViewMode";
    public const string SyncScrollSettingKey = "MarkdownViewer_SyncScroll";

    private readonly CompositeDisposable _markdownComposite = new();
    private readonly ISettingsService _settingsService;

    private bool _showEditor = true;
    private bool _showPreview = true;
    private bool _isSyncScrollEnabled;
    private string? _markdownText;

    public MarkdownEditViewModel(string fullPath, ILogger logger, IFileIconService fileIconService,
        ISettingsService settingsService, IMainDockService mainDockService, ILanguageManager languageManager,
        IWindowService windowService, IProjectExplorerService projectExplorerService, IErrorService errorService,
        BackupService backupService) : base(fullPath, logger, fileIconService, settingsService, mainDockService,
        languageManager, windowService, projectExplorerService, errorService, backupService)
    {
        _settingsService = settingsService;
        _isSyncScrollEnabled = settingsService.GetSettingValue<bool>(SyncScrollSettingKey);
        ApplyViewMode(settingsService.GetSettingValue<int>(ViewModeSettingKey));

        FormatCommand = new RelayCommand<MarkdownFormat>(Format, _ => ShowEditor && !IsReadOnly);
        ToggleEditorCommand = new RelayCommand(() => ShowEditor = !ShowEditor);
        TogglePreviewCommand = new RelayCommand(() => ShowPreview = !ShowPreview);

        // Keep the preview in sync with the editor content. The document instance can be
        // replaced when the file is (re)loaded, so we listen to both events.
        Editor.DocumentChanged += OnEditorChanged;

        Observable.FromEventPattern(
                h => Editor.TextChanged += h,
                h => Editor.TextChanged -= h)
            .Throttle(TimeSpan.FromMilliseconds(250))
            .Subscribe(_ => UpdateMarkdown())
            .DisposeWith(_markdownComposite);
    }

    public RelayCommand<MarkdownFormat> FormatCommand { get; }

    public RelayCommand ToggleEditorCommand { get; }

    public RelayCommand TogglePreviewCommand { get; }

    public string? MarkdownText
    {
        get => _markdownText;
        private set => SetProperty(ref _markdownText, value);
    }

    /// <summary>Whether the editor and the preview scroll together.</summary>
    public bool IsSyncScrollEnabled
    {
        get => _isSyncScrollEnabled;
        set
        {
            if (SetProperty(ref _isSyncScrollEnabled, value))
                _settingsService.SetSettingValue(SyncScrollSettingKey, value);
        }
    }

    public bool ShowEditor
    {
        get => _showEditor;
        set
        {
            // Always keep at least one pane visible.
            if (!value && !ShowPreview) ShowPreview = true;
            if (SetProperty(ref _showEditor, value))
            {
                OnPropertyChanged(nameof(IsSplitterVisible));
                OnPropertyChanged(nameof(EditorColumnWidth));
                OnPropertyChanged(nameof(ViewModeIndex));
            }
        }
    }

    public bool ShowPreview
    {
        get => _showPreview;
        set
        {
            // Always keep at least one pane visible.
            if (!value && !ShowEditor) ShowEditor = true;
            if (SetProperty(ref _showPreview, value))
            {
                OnPropertyChanged(nameof(IsSplitterVisible));
                OnPropertyChanged(nameof(PreviewColumnWidth));
                OnPropertyChanged(nameof(ViewModeIndex));
                if (value) UpdateMarkdown();
            }
        }
    }

    public bool IsSplitterVisible => ShowEditor && ShowPreview;

    /// <summary>0 = editor only, 1 = split, 2 = preview only.</summary>
    public int ViewModeIndex
    {
        get => ShowEditor && ShowPreview ? 1 : ShowPreview ? 2 : 0;
        set
        {
            if (value < 0 || value == ViewModeIndex) return;
            ApplyViewMode(value);
            // The next markdown file opens in the layout chosen last
            _settingsService.SetSettingValue(ViewModeSettingKey, value);
        }
    }

    /// <summary>Star width when the editor is visible, collapsed otherwise.</summary>
    public GridLength EditorColumnWidth =>
        ShowEditor ? new GridLength(1, GridUnitType.Star) : new GridLength(0, GridUnitType.Auto);

    /// <summary>Star width when the preview is visible, collapsed otherwise.</summary>
    public GridLength PreviewColumnWidth =>
        ShowPreview ? new GridLength(1, GridUnitType.Star) : new GridLength(0, GridUnitType.Auto);

    public override void JumpToLine(int lineNumber, bool select = true)
    {
        ShowEditor = true;
        base.JumpToLine(lineNumber, select);
    }

    public override void Select(int offset, int length)
    {
        ShowEditor = true;
        base.Select(offset, length);
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(ShowEditor) or nameof(IsReadOnly)) FormatCommand?.NotifyCanExecuteChanged();
    }

    private void ApplyViewMode(int mode)
    {
        // Enable the new pane before hiding the other so at least one stays visible throughout
        if (mode != 0) ShowPreview = true;
        if (mode != 2) ShowEditor = true;
        if (mode == 0) ShowPreview = false;
        if (mode == 2) ShowEditor = false;
    }

    private void Format(MarkdownFormat format)
    {
        if (Editor.Document is not { } document) return;

        var edit = MarkdownFormatter.Apply(format, document.Text, Editor.SelectionStart, Editor.SelectionLength);
        document.Replace(edit.Offset, edit.Length, edit.Text);
        Editor.Select(edit.SelectionStart, edit.SelectionLength);
        Editor.TextArea.Caret.BringCaretToView();
        Editor.TextArea.Focus();
    }

    private void OnEditorChanged(object? sender, EventArgs e)
    {
        UpdateMarkdown();
    }

    private void UpdateMarkdown()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(UpdateMarkdown);
            return;
        }

        // Rendered once the preview is shown again
        if (!ShowPreview) return;

        MarkdownText = Editor.Document?.Text ?? string.Empty;
    }

    public override bool OnClose()
    {
        var result = base.OnClose();
        if (!result) return false;

        Editor.DocumentChanged -= OnEditorChanged;
        _markdownComposite.Dispose();
        return true;
    }
}
