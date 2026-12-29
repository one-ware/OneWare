using System.Collections.ObjectModel;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DynamicData;
using DynamicData.Binding;
using Microsoft.Extensions.Logging;
using OneWare.Essentials.Helpers;
using OneWare.Essentials.Services;
using OneWare.Essentials.ViewModels;
using OneWare.Vcd.Parser;
using OneWare.Vcd.Parser.Data;
using OneWare.Vcd.Viewer.Context;
using OneWare.Vcd.Viewer.Models;
using OneWare.WaveFormViewer.ViewModels;
using OneWare.Essentials.Extensions;

namespace OneWare.Vcd.Viewer.ViewModels;

public class VcdViewModel : ExtendedDocument, IStreamableDocument
{
    private readonly ISettingsService _settingsService;

    private CancellationTokenSource _cancellationTokenSource = new();
    private CompositeDisposable _compositeDisposable = new();
    private bool _isLiveExecution;

    private VcdContext? _lastContext;

    /// <summary>
    ///     A file that did not change for this time is complete.
    /// </summary>
    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(1);

    private int _loadingThreads;

    private IWaveformReader? _reader;
    private VcdFile? _vcdFile;
    private bool _waitLiveExecution;

    public VcdViewModel(string fullPath, IProjectExplorerService projectExplorerService,
        IMainDockService mainDockService, IFileIconService fileIconService,
        ISettingsService settingsService, IWindowService windowService)
        : base(fullPath, fileIconService, projectExplorerService, mainDockService, windowService)
    {
        WaveFormViewer.ExtendSignals = true;

        _settingsService = settingsService;

        SetTitle(0);

        settingsService.GetSettingObservable<int>("VcdViewer_LoadingThreads").Subscribe(x => { LoadingThreads = x; });
        _ = settingsService.Bind("VcdViewer_LoadingThreads", this.WhenValueChanged(x => x.LoadingThreads));

        LoadingThreadOptions = settingsService.GetComboOptions<int>("VcdViewer_LoadingThreads");

        WaveFormViewer.Signals.ToObservableChangeSet().Subscribe(_ => MarkIfDirty());
        WaveFormViewer.Signals.ToObservableChangeSet().Transform(signal =>
                Observable.Merge(signal.WhenValueChanged(x => x.FixedPointShift).Select(object? (_) => null),
                    signal.WhenValueChanged(x => x.AutomaticFixedPointShift).Select(object? (_) => null),
                    signal.WhenValueChanged(x => x.DataType).Select(object? (_) => null),
                    signal.WhenValueChanged(x => x.SeparatorLabel).Select(object? (_) => null)))
            .MergeMany(x => x)
            .Subscribe(_ => MarkIfDirty());
    }

    public ObservableCollection<VcdScopeModel> Scopes { get; } = new();

    public VcdScopeModel? SelectedScope
    {
        get;
        set => SetProperty(ref field, value);
    }

    public IVcdSignal? SelectedSignal
    {
        get;
        set => SetProperty(ref field, value);
    }

    public int[] LoadingThreadOptions { get; }

    public int LoadingThreads
    {
        get => _loadingThreads;
        set => SetProperty(ref _loadingThreads, value);
    }

    public WaveFormViewModel WaveFormViewer { get; } = new();

    /// <summary>
    ///     Completes when <see cref="Scopes" /> is filled. The values can still be loading then.
    /// </summary>
    public Task DefinitionLoaded { get; private set; } = Task.CompletedTask;

    public override string CloseWarningMessage =>
        $"Do you want to save the current view to the file {Path.GetFileName(FullPath)}? All added signals will be opened automatically next time!";

    public void PrepareLiveStream()
    {
        _waitLiveExecution = true;
    }

    private static string GetSaveFilePath(string vcdPath)
    {
        return Path.Combine(Path.GetDirectoryName(vcdPath) ?? "",
            Path.GetFileNameWithoutExtension(vcdPath) + ".vcdconf");
    }

    public override void InitializeContent()
    {
        base.InitializeContent();
        SetTitle(0);
    }

    protected override void UpdateCurrentFile(string? oldPath)
    {
        Refresh();
    }

    public void Refresh()
    {
        WaveFormViewer.MarkerOffset = long.MaxValue;
        if (!string.IsNullOrWhiteSpace(FullPath) && !_isLiveExecution)
        {
            if (_waitLiveExecution)
            {
                _isLiveExecution = true;
                _waitLiveExecution = false;
            }

            _ = LoadAsync();
        }
    }

    private async Task<bool> LoadAsync()
    {
        Reset();

        var definitionLoaded = new TaskCompletionSource();
        DefinitionLoaded = definitionLoaded.Task;

        IsLoading = true;
        _cancellationTokenSource = new CancellationTokenSource();
        var token = _cancellationTokenSource.Token;

        Scopes.Clear();

        try
        {
            var live = _isLiveExecution;
            var isLoaded = await LoadInternalAsync(definitionLoaded, token);
            // The file was closed or is loaded again, so this must not change the state anymore
            token.ThrowIfCancellationRequested();
            LoadingFailed = !isLoaded;

            WaveFormViewer.LoadingMarkerOffset = long.MaxValue;

            SetTitle(0);

            if (live)
            {
                await Task.Delay(200, token);
                _isLiveExecution = false;
                SetTitle(0);
            }
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception e)
        {
            if (token.IsCancellationRequested) return false;

            // FST and GHW files can not be read before the simulator has finished them
            if (e is InvalidDataException && IsBeingWritten())
            {
                _ = LoadAgainAsync(token);
                return false;
            }

            ContainerLocator.Container.Resolve<ILogger>().Error(e.Message, e);
            LoadingFailed = true;
            _isLiveExecution = false;
            WaveFormViewer.LoadingMarkerOffset = long.MaxValue;
            SetTitle(0);
        }
        finally
        {
            definitionLoaded.TrySetResult();
        }

        IsLoading = false;
        CheckIsDirty();

        await Task.Delay(200);

        return true;
    }

    private bool IsBeingWritten()
    {
        return File.Exists(FullPath) && DateTime.UtcNow - File.GetLastWriteTimeUtc(FullPath) < WriteTimeout;
    }

    private async Task LoadAgainAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(WriteTimeout, CancellationToken.None);
        if (!cancellationToken.IsCancellationRequested) await LoadAsync();
    }

    private async Task<bool> LoadInternalAsync(TaskCompletionSource definitionLoaded,
        CancellationToken cancellationToken)
    {
        var context = !WaveFormViewer.Signals.Any()
            ? await VcdContextManager.LoadContextAsync(GetSaveFilePath(FullPath))
            : null;

        _lastContext = context ?? new VcdContext(new List<VcdContextSignal>());

        if (cancellationToken.IsCancellationRequested) return false;

        var path = FullPath;
        var (reader, vcdFile) = await Task.Run(() =>
        {
            var newReader = WaveformReader.Open(path);
            return (newReader, newReader.ReadDefinition());
        }, cancellationToken);

        if (cancellationToken.IsCancellationRequested) return false;

        _reader = reader;
        _vcdFile = vcdFile;

        // Some simulators write the signals of the top level without a scope
        if (_vcdFile.Definition.Signals.Count > 0)
        {
            var topScope = new VcdScope(_vcdFile.Definition, Path.GetFileNameWithoutExtension(path).Replace(' ', '_'));
            topScope.Signals.AddRange(_vcdFile.Definition.Signals);
            Scopes.Add(new VcdScopeModel(topScope));
        }

        Scopes.AddRange(_vcdFile.Definition.Scopes.Where(x => x.Signals.Count != 0 || x.Scopes.Count != 0)
            .Select(x => new VcdScopeModel(x)));
        definitionLoaded.TrySetResult();

        WaveFormViewer.TimeScale = _vcdFile.Definition.TimeScale;

        var lastTime = !_isLiveExecution ? await reader.FindLastTimeAsync() : 0;

        if (cancellationToken.IsCancellationRequested) return false;

        if (context?.OpenSignals is null)
        {
            var currentSignals = WaveFormViewer.RootSignals.ToArray();
            WaveFormViewer.Signals.Clear();
            foreach (var signal in currentSignals)
                if (_vcdFile.Definition.SignalRegister.TryGetValue(signal.Signal.Id, out var vcdSignal))
                {
                    var model = WaveFormViewer.AddSignal(vcdSignal);
                    model.DataType = signal.DataType;
                    model.AutomaticFixedPointShift = signal.AutomaticFixedPointShift;
                    model.FixedPointShift = signal.FixedPointShift;
                    model.SeparatorLabel = signal.SeparatorLabel;
                    if (signal.IsExpanded) WaveFormViewer.ToggleExpanded(model);
                }
        }
        else
        {
            ApplyContext(context, _vcdFile.Definition.SignalRegister);
        }

        // Without a known last time, the maximum grows while loading
        WaveFormViewer.Max = lastTime ?? 0;

        //Progress Handling
        var currentProgress = 0;
        var progress = new Progress<int>(x => currentProgress = x);

        var disposable = DispatcherTimer.Run(() =>
            {
                if (cancellationToken.IsCancellationRequested) return false;

                ReportProgress(currentProgress);
                return true;
            }, TimeSpan.FromMilliseconds(100), DispatcherPriority.MaxValue)
            .DisposeWith(_compositeDisposable);

        try
        {
            await reader.ReadSignalsAsync(progress, LoadingThreads, _isLiveExecution && reader.SupportsLive,
                cancellationToken);
            await reader.LoadSignalsAsync(WaveFormViewer.Signals.Select(x => x.Signal).ToArray(), cancellationToken);
        }
        finally
        {
            disposable.Dispose();

            // Damaged files show the values that could be read
            if (!cancellationToken.IsCancellationRequested) ShowLoadedValues();
        }

        return true;
    }

    private void ShowLoadedValues()
    {
        if (_vcdFile?.Definition.GetLastChangeTime() is { } lastTime && lastTime > WaveFormViewer.Max)
            WaveFormViewer.Max = lastTime;

        foreach (var signal in WaveFormViewer.Signals) signal.Signal.Invalidate();
        WaveFormViewer.RefreshMarkerValues();
    }

    /// <summary>
    ///     Loads the values of added signals, for formats that do not load all values.
    /// </summary>
    private async Task LoadAddedSignalsAsync(params IVcdSignal[] signals)
    {
        if (_reader is not { } reader) return;

        var token = _cancellationTokenSource.Token;
        try
        {
            await reader.LoadSignalsAsync(signals, token);
            if (!token.IsCancellationRequested) ShowLoadedValues();
        }
        catch (OperationCanceledException)
        {
            // The file was closed or is loaded again
        }
        catch (Exception e)
        {
            ContainerLocator.Container.Resolve<ILogger>().Error(e.Message, e);
            LoadingFailed = true;
        }
    }

    private void ApplyContext(VcdContext context, IReadOnlyDictionary<string, IVcdSignal> signalRegister)
    {
        foreach (var (signal, vcdSignal) in VcdContextManager.ResolveSignals(context, signalRegister))
        {
            var model = WaveFormViewer.AddSignal(vcdSignal);
            model.DataType = signal.DataType;
            model.AutomaticFixedPointShift = signal.AutomaticFixedPointShift;
            model.FixedPointShift = signal.FixedPointShift;
            model.SeparatorLabel = signal.SeparatorLabel;
            if (signal.IsExpanded) WaveFormViewer.ToggleExpanded(model);
        }
    }

    private VcdContext CreateContext()
    {
        return new VcdContext(WaveFormViewer.RootSignals.Select(x =>
                new VcdContextSignal(x.Signal.Id, x.DataType, x.AutomaticFixedPointShift, x.FixedPointShift)
                {
                    Name = x.Signal.Name,
                    SeparatorLabel = x.SeparatorLabel,
                    IsExpanded = x.IsExpanded
                })
            .ToArray());
    }

    private static readonly FilePickerFileType ProfileFileType = new("Waveform Profile")
    {
        Patterns = ["*.vcdconf"]
    };

    /// <summary>
    ///     Saves the displayed signals, their formats and separators to a profile file.
    /// </summary>
    public async Task SaveProfileAsync(Control owner)
    {
        if (TopLevel.GetTopLevel(owner) is not { } topLevel) return;

        var path = await StorageProviderHelper.SelectSaveFileAsync(topLevel, "Save Waveform Profile",
            Path.GetDirectoryName(FullPath), ".vcdconf", Path.GetFileNameWithoutExtension(FullPath) + ".vcdconf",
            true, ProfileFileType);

        if (path != null) await VcdContextManager.SaveContextAsync(path, CreateContext());
    }

    /// <summary>
    ///     Replaces the displayed signals with the signals of a profile file.
    /// </summary>
    public async Task LoadProfileAsync(Control owner)
    {
        if (_vcdFile == null || TopLevel.GetTopLevel(owner) is not { } topLevel) return;

        var path = await StorageProviderHelper.SelectFileAsync(topLevel, "Load Waveform Profile",
            Path.GetDirectoryName(FullPath), ProfileFileType);

        if (path == null || await VcdContextManager.LoadContextAsync(path) is not { } context || _vcdFile == null)
            return;

        WaveFormViewer.Signals.Clear();
        ApplyContext(context, _vcdFile.Definition.SignalRegister);
        MarkIfDirty();
        await LoadAddedSignalsAsync(WaveFormViewer.Signals.Select(x => x.Signal).ToArray());
    }

    private void ReportProgress(int progress)
    {
        if (_vcdFile == null) return;

        SetTitle(progress);

        if (_vcdFile.Definition.GetLastChangeTime() is not { } lastTime) return;

        if (lastTime > WaveFormViewer.Max) WaveFormViewer.Max = lastTime;
        WaveFormViewer.LoadingMarkerOffset = lastTime;
        foreach (var signal in WaveFormViewer.Signals) signal.Signal.Invalidate();
    }

    private void SetTitle(int progress)
    {
        var fileName = Path.GetFileName(FullPath);
        var title = _isLiveExecution ? $"{fileName} - LIVE" : $"{fileName}";
        if(progress > 0 && !_isLiveExecution) title += $" ({progress}%)";
        Title = title;
    }

    public void AddSignal(IVcdSignal signal)
    {
        WaveFormViewer.AddSignal(signal);
        MarkIfDirty();
        _ = LoadAddedSignalsAsync(signal);
    }

    protected override void Reset()
    {
        _cancellationTokenSource.Cancel();
        _compositeDisposable.Dispose();
        _compositeDisposable = new CompositeDisposable();

        //Manual cleanup because ViewModel is stuck somewhere
        WaveFormViewer.Signals.Clear();
        SelectedSignal = null;
        SelectedScope = null;
        Scopes.Clear();

        _vcdFile = null;
        _reader = null;
    }

    public override async Task<bool> SaveAsync()
    {
        if (!_settingsService.GetSettingValue<bool>("VcdViewer_SaveView_Enable")) return true;
        var context = CreateContext();
        var result = await VcdContextManager.SaveContextAsync(GetSaveFilePath(FullPath), context);
        if (result)
        {
            IsDirty = false;
            _lastContext = context;
        }

        return result;
    }

    private void MarkIfDirty()
    {
        if (!_settingsService.GetSettingValue<bool>("VcdViewer_SaveView_Enable")) return;
        IsDirty = CheckIsDirty();
    }

    private bool CheckIsDirty()
    {
        if (_lastContext?.OpenSignals == null) return true;
        var openSignalsContext = _lastContext.OpenSignals.ToArray();

        var signals = WaveFormViewer.RootSignals.ToArray();

        if (openSignalsContext.Length != signals.Length) return true;

        for (var i = 0; i < openSignalsContext.Length; i++)
            if (openSignalsContext[i].Id != signals[i].Signal.Id ||
                openSignalsContext[i].DataType != signals[i].DataType
                || openSignalsContext[i].AutomaticFixedPointShift != signals[i].AutomaticFixedPointShift
                || openSignalsContext[i].FixedPointShift != signals[i].FixedPointShift
                || openSignalsContext[i].SeparatorLabel != signals[i].SeparatorLabel
                || openSignalsContext[i].IsExpanded != signals[i].IsExpanded)
                return true;
        return false;
    }
}
