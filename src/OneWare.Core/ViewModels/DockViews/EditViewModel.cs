using System.Collections.ObjectModel;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using CommunityToolkit.Mvvm.Input;
using DynamicData.Binding;
using Microsoft.Extensions.Logging;
using OneWare.Core.Services;
using OneWare.Essentials.EditorExtensions;
using OneWare.Essentials.Enums;
using OneWare.Essentials.Extensions;
using OneWare.Essentials.Helpers;
using OneWare.Essentials.LanguageService;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;
using OneWare.Essentials.ViewModels;

namespace OneWare.Core.ViewModels.DockViews;

public class EditViewModel : ExtendedDocument, IEditor
{
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.FromArgb(150, 175, 50, 50));
    private static readonly IBrush WarningBrush = new SolidColorBrush(Color.FromArgb(150, 155, 155, 0));
    private readonly BackupService _backupService;
    private readonly IErrorService _errorService;
    private readonly ILanguageManager _languageManager;

    private readonly IMainDockService _mainDockService;
    private readonly ISettingsService _settingsService;
    private readonly IWindowService _windowService;

    private CompositeDisposable _composite = new();

    private IEnumerable<ErrorListItem>? _diagnostics;
    private int _loadGeneration;

    public EditViewModel(string fullPath, ILogger logger, IFileIconService fileIconService, ISettingsService settingsService,
        IMainDockService mainDockService, ILanguageManager languageManager, IWindowService windowService,
        IProjectExplorerService projectExplorerService, IErrorService errorService,
        BackupService backupService) : base(fullPath, fileIconService, projectExplorerService, mainDockService, windowService)
    {
        _settingsService = settingsService;
        _mainDockService = mainDockService;
        _windowService = windowService;
        _languageManager = languageManager;
        _errorService = errorService;
        _backupService = backupService;

        TopExtensions = windowService.GetUiExtensions("EditView_Top");
        BottomExtensions = windowService.GetUiExtensions("EditView_Bottom");

        Title = $"Loading {Path.GetFileName(fullPath)}";

        logger.Log("Initializing " + fullPath);

        Undo = new RelayCommand(() => Editor.Undo());
        Redo = new RelayCommand(() => Editor.Redo());

        _languageManager.LanguageSupportAdded += (_, s) =>
        {
            if (Path.GetExtension(FullPath) == s)
                Dispatcher.UIThread.Post(() => UpdateCurrentFile(FullPath));
        };

        this.WhenValueChanged(x => x.Diagnostics).Subscribe(x =>
        {
            List<ScrollInfoLine> scrollInfo = new();

            if (_diagnostics != null)
            {
                Editor.MarkerService.SetDiagnostics(_diagnostics);

                // Editor.ModificationService.SetModification("Errors", _diagnostics.Where(x => x.Type == ErrorType.Error).Select(b =>
                // {
                //     var off = b.GetOffset(Editor.Document);
                //     return new TextModificationService.TextModificationSegment(off.startOffset, off.endOffset)
                //     {
                //         Brush = _errorBrushText
                //     };
                // }).ToArray());

                var errorLines = _diagnostics
                    .Where(b => b.Type is ErrorType.Error)
                    .Select(c => c.StartLine)
                    .Distinct();

                var warningLines = _diagnostics
                    .Where(b => b.Type is ErrorType.Warning)
                    .Select(c => c.StartLine)
                    .Distinct();

                scrollInfo.AddRange(warningLines.Select(l => new ScrollInfoLine(l, WarningBrush)));
                scrollInfo.AddRange(errorLines.Select(l => new ScrollInfoLine(l, ErrorBrush)));
            }

            ScrollInfo.Refresh("ErrorContext", scrollInfo.ToArray());
            Editor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        });

        _errorService.ErrorRefresh += (sender, o) =>
        {
            if (o is string path && path.EqualPaths(FullPath))
                Diagnostics = _errorService.GetErrorsForFile(FullPath);
        };

        _settingsService.GetSettingObservable<bool>("Editor_UseSpaces").Subscribe(x =>
        {
            Editor.Options.ConvertTabsToSpaces = x;
        });

        _settingsService.GetSettingObservable<int>("Editor_IndentationSize").Subscribe(x =>
        {
            Editor.Options.IndentationSize = x;
        });
    }

    public bool DisableEditViewEvents { get; private set; }

    public ITypeAssistance? TypeAssistance
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public ScrollInfoContext ScrollInfo { get; } = new();

    public IEnumerable<ErrorListItem>? Diagnostics
    {
        get => _diagnostics;
        set => SetProperty(ref _diagnostics, value);
    }

    public ObservableCollection<OneWareUiExtension> TopExtensions { get; }
    public ObservableCollection<OneWareUiExtension> BottomExtensions { get; }

    public ExtendedTextEditor Editor { get; } = new();

    public TextDocument CurrentDocument => Editor.Document;

    public event EventHandler? FileSaved;

    protected override void UpdateCurrentFile(string? oldPath)
    {
        Reset();

        if (string.IsNullOrWhiteSpace(FullPath)) throw new NullReferenceException(nameof(FullPath));

        Diagnostics = _errorService.GetErrorsForFile(FullPath);

        var generation = _loadGeneration;

        async Task OnInitialized()
        {
            var result = await LoadAsync(generation);

            // A newer reload started while this one was loading; that one sets up the editor.
            if (generation != _loadGeneration) return;

            var disableAfterSetting =
                (int)_settingsService.GetSettingValue<double>("TypeAssistance_DisableLargeFile_Min");
            DisableEditViewEvents = CurrentDocument.TextLength > disableAfterSetting;
            if (DisableEditViewEvents)
            {
                ContainerLocator.Container.Resolve<ILogger>()
                    .Warning("Some features are disabled for this large file to reduce performance loss");
            }
            else
            {
                var scope = _languageManager.GetTextMateScopeByExtension(Path.GetExtension(FullPath));
                if (scope != null)
                {
                    if (Editor.TextMateInstallation == null) Editor.InitTextmate(_languageManager.RegistryOptions);
                    Editor.TextMateInstallation?.SetGrammar(scope);
                    _languageManager.WhenValueChanged(x => x.CurrentEditorTheme).Subscribe(x =>
                    {
                        Editor.TextMateInstallation?.SetTheme(x);
                    }).DisposeWith(_composite);
                }
                else
                {
                    if (Editor.TextMateInstallation != null) Editor.RemoveTextmate();
                }

                Observable.FromEventPattern(
                        h => Editor.Document.TextChanged += h,
                        h => Editor.Document.TextChanged -= h)
                    .Subscribe(x => { IsDirty = true; }).DisposeWith(_composite);

                if (result) InitTypeAssistance();
            }
        }

        _ = OnInitialized();
    }

    private void InitTypeAssistance()
    {
        if (string.IsNullOrWhiteSpace(FullPath)) return;

        TypeAssistance = _languageManager.GetTypeAssistance(this);

        if (TypeAssistance != null)
        {
            Editor.SetEnableBreakpoints(TypeAssistance, FullPath);

            if (TypeAssistance.FoldingStrategy != null)
            {
                _settingsService.GetSettingObservable<bool>("Editor_UseFolding").Subscribe(x =>
                {
                    Editor.SetEnableFolding(x);
                    if (x) UpdateFolding();
                }).DisposeWith(_composite);

                Observable.FromEventPattern(
                        h => Editor.Document.LineCountChanged += h,
                        h => Editor.Document.LineCountChanged -= h)
                    .Subscribe(x => { UpdateFolding(); }).DisposeWith(_composite);
            }

            // Observable.FromEventPattern(
            //         h => TypeAssistance.AssistanceActivated += h,
            //         h => TypeAssistance.AssistanceActivated -= h)
            //     .Subscribe(x =>
            //     {
            //         
            //     });
            //
            Observable.FromEventPattern(
                    h => TypeAssistance.AssistanceDeactivated += h,
                    h => TypeAssistance.AssistanceDeactivated -= h)
                .Subscribe(x => { }).DisposeWith(_composite);

            TypeAssistance.Open();
        }
    }

    private void UpdateFolding()
    {
        if (_settingsService.GetSettingValue<bool>("Editor_UseFolding") && Editor.FoldingManager != null)
            TypeAssistance?.FoldingStrategy?.UpdateFoldings(Editor.FoldingManager, CurrentDocument);
    }

    public void AutoIndent()
    {
        TypeAssistance?.AutoIndent();
    }

    public void Format()
    {
        TypeAssistance?.Format();
    }

    public void Comment()
    {
        TypeAssistance?.Comment();
    }

    public void Uncomment()
    {
        TypeAssistance?.Uncomment();
    }

    #region Jump

    public override void GoToDiagnostic(ErrorListItem item)
    {
        var offset = item.GetOffset(CurrentDocument);
        Select(offset.startOffset, offset.endOffset - offset.startOffset);
    }

    public async Task<bool> WaitForEditorReadyAsync()
    {
        const int timeOut = 1000;
        var now = DateTime.Now.Millisecond;
        while (DateTime.Now.Millisecond - now < timeOut)
        {
            if (Editor is { IsInitialized: true }) return true;
            await Task.Delay(100);
        }

        return false;
    }

    public void JumpToLine(int lineNumber, bool select = true)
    {
        _ = JumpToLineAsync(lineNumber, select);
    }

    private async Task JumpToLineAsync(int lineNumber, bool select = true)
    {
        if (!await WaitForEditorReadyAsync()) return;
        await Task.Delay(100);
        if (lineNumber <= CurrentDocument.LineCount)
        {
            var line = CurrentDocument.GetLineByNumber(lineNumber);
            if (select) Editor.Select(line.Offset, line.Length);
            Editor.CaretOffset = line.Offset;
            Editor.TextArea.Caret.BringCaretToView(Editor.ViewportHeight / 3);
        }
    }

    public void Select(int offset, int length)
    {
        _ = SelectAsync(offset, length);
    }

    public override bool OnClose()
    {
        var r = base.OnClose();
        if (!r) return false;
        _composite.Dispose();
        return true;
    }

    private async Task SelectAsync(int offset, int length)
    {
        if (!await WaitForEditorReadyAsync()) return;
        await Task.Delay(100);
        if (offset + length <= Editor.Text.Length)
        {
            Editor.Select(offset, length);
            Editor.CaretOffset = offset;
            Editor.TextArea.Caret.BringCaretToView(Editor.ViewportHeight / 2);
        }
    }

    #endregion

    #region LoadAndSave

    protected override void Reset()
    {
        _loadGeneration++;
        Editor.SetEnableFolding(false);
        TypeAssistance?.Close();
        _composite.Dispose();
        _composite = new CompositeDisposable();
    }

    public override async Task<bool> SaveAsync()
    {
        if (IsReadOnly || string.IsNullOrWhiteSpace(FullPath)) return true;

        try
        {
            await PlatformHelper.WriteTextFileAsync(FullPath, CurrentDocument.Text);
        }
        catch (Exception e)
        {
            ContainerLocator.Container.Resolve<ILogger>()?.Error(e.Message, e);
            return false;
        }

        ContainerLocator.Container.Resolve<ILogger>()
            ?.Log($"Saved {Path.GetFileName(FullPath)}!");

        IsDirty = false;
        LastSaveTime = DateTime.Now;
        LoadingFailed = false;

        FileSaved?.Invoke(this, EventArgs.Empty);

        return true;
    }

    private async Task<bool> LoadAsync(int generation)
    {
        if (string.IsNullOrWhiteSpace(FullPath)) return false;

        IsLoading = true;

        var success = true;
        try
        {
            await using var stream = File.OpenRead(FullPath);
            using var reader = new StreamReader(stream);

            var doc = await Task.Run(() =>
            {
                var d = new TextDocument(reader.ReadToEnd());
                d.SetOwnerThread(null);
                return d;
            });

            // Overtaken by a newer reload (or the tab was closed): showing this document now would replace
            // the newer content, so leave the editor and its loading state to the newer reload.
            if (generation != _loadGeneration) return false;

            doc.SetOwnerThread(Thread.CurrentThread);

            Editor.Document = doc;

            LastSaveTime = File.GetLastWriteTime(FullPath);

            CurrentDocument.UndoStack.ClearAll();
        }
        catch (Exception e)
        {
            if (generation != _loadGeneration) return false;

            ContainerLocator.Container.Resolve<ILogger>()
                ?.Error($"Failed loading file {FullPath}", e, false);

            success = false;
        }

        IsLoading = false;
        LoadingFailed = !success;
        IsDirty = false;

        if (success) _ = _backupService.SearchForBackupAsync(FullPath);

        return success;
    }


    #endregion
}
