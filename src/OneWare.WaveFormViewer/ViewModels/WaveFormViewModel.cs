using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DynamicData.Binding;
using OneWare.Essentials.Enums;
using OneWare.Essentials.Helpers;
using OneWare.Essentials.Services;
using OneWare.Vcd.Parser.Data;
using OneWare.WaveFormViewer.Enums;
using OneWare.WaveFormViewer.Models;

namespace OneWare.WaveFormViewer.ViewModels;

public class WaveFormViewModel : ObservableObject
{
    private static readonly IBrush[] WaveColors =
        [Brushes.Lime, Brushes.Cyan, Brushes.Magenta, Brushes.Yellow];

    private long _cursorOffset;

    private bool _extendSignals;

    private long _loadingMarkerOffset = long.MaxValue;

    private long _markerOffset = long.MaxValue;

    private long _max;

    private long _offset;

    private long _secondMarkerOffset = long.MaxValue;

    private WaveModel? _selectedSignal;

    private long _timeScale = 1;

    private int _zoomLevel;

    private double _zoomMultiply = 1;

    public int MinZoomLevel { get; } = -2;
    public int MaxZoomLevel { get; private set; } = 1;

    public WaveFormViewModel()
    {
        Signals.CollectionChanged += (_, _) =>
        {
            if (ObjectView.Model is { } model && !Signals.Contains(model)) ObjectView.Model = null;
            UpdateObjectView();
            OnPropertyChanged(nameof(CanShowObjectView));
        };
    }

    /// <summary>
    ///     All rows, including the elements of expanded records and arrays.
    /// </summary>
    public ObservableCollection<WaveModel> Signals { get; } = [];

    /// <summary>
    ///     The added signals, without the elements of expanded records and arrays.
    /// </summary>
    public IEnumerable<WaveModel> RootSignals => Signals.Where(x => x.IsRoot);

    public WaveModel? SelectedSignal
    {
        get => _selectedSignal;
        set
        {
            if (SetProperty(ref _selectedSignal, value)) UpdateObjectView();
        }
    }

    public ObjectViewModel ObjectView { get; } = new();

    /// <summary>
    ///     Whether there are records or arrays for the object view, or it has to be closed.
    /// </summary>
    public bool CanShowObjectView => IsObjectViewVisible || Signals.Any(x => x.IsComposite);

    public bool IsObjectViewVisible
    {
        get;
        set
        {
            if (!SetProperty(ref field, value)) return;
            UpdateObjectView();
            OnPropertyChanged(nameof(CanShowObjectView));
        }
    }

    public ObservableCollection<WaveModel> SelectedSignals { get; } = [];

    /// <summary>
    ///     1 = 1 fs
    /// </summary>
    public long TimeScale
    {
        get => _timeScale;
        set
        {
            SetProperty(ref _timeScale, value);
            TimeScaleUnit = TimeHelper.GetTimeScaleFromUnit(TimeScale);
        }
    }

    public string TimeScaleUnit { get; private set; } = string.Empty;

    public bool ExtendSignals
    {
        get => _extendSignals;
        set => SetProperty(ref _extendSignals, value);
    }

    public long Offset
    {
        get => _offset;
        set => SetProperty(ref _offset, value > 0 ? value : 0);
    }

    public long ViewPortWidth => (long)(Max / ZoomMultiply);

    public long Max
    {
        get => _max;
        set
        {
            SetProperty(ref _max, value);
            OnPropertyChanged(nameof(ViewPortWidth));
            OnPropertyChanged(nameof(MaxScroll));

            MaxZoomLevel = Max > 0 ? (int)Math.Log2(Max) : 0;
        }
    }

    public long MaxScroll => Max - ViewPortWidth;

    public int ZoomLevel
    {
        get => _zoomLevel;
        set
        {
            if (value < MinZoomLevel) value = MinZoomLevel;
            if (value > MaxZoomLevel) value = MaxZoomLevel;

            SetProperty(ref _zoomLevel, value);

            ZoomMultiply = Math.Pow(2, value);

            if (ZoomMultiply >= 1)
            {
                var currentOffsetWidth = Max / (long)ZoomMultiply;
                if (MarkerOffset != long.MaxValue)
                    Offset = MarkerOffset - currentOffsetWidth / 2;
            }
        }
    }

    public double ZoomMultiply
    {
        get => _zoomMultiply;
        private set
        {
            SetProperty(ref _zoomMultiply, value);
            OnPropertyChanged(nameof(ViewPortWidth));
            OnPropertyChanged(nameof(MaxScroll));
        }
    }

    public long CursorOffset
    {
        get => _cursorOffset;
        set
        {
            SetProperty(ref _cursorOffset, value >= 0 ? value : 0);
            OnPropertyChanged(nameof(CursorText));
        }
    }

    public long MarkerOffset
    {
        get => _markerOffset;
        set
        {
            SetProperty(ref _markerOffset, value >= 0 ? value : 0);
            OnPropertyChanged(nameof(MarkerText));
            OnPropertyChanged(nameof(MarkerTextOriginal));
            SetSignalMarkerValues(MarkerOffset);
        }
    }

    public long SecondMarkerOffset
    {
        get => _secondMarkerOffset;
        set
        {
            SetProperty(ref _secondMarkerOffset, value >= 0 ? value : 0);
            OnPropertyChanged(nameof(MarkerText));
            OnPropertyChanged(nameof(MarkerTextOriginal));
            OnPropertyChanged(nameof(HasSecondMarker));
            SetSignalMarkerValues(HasSecondMarker ? SecondMarkerOffset : MarkerOffset);
        }
    }

    public bool HasSecondMarker => SecondMarkerOffset != long.MaxValue;

    public long LoadingMarkerOffset
    {
        get => _loadingMarkerOffset;
        set
        {
            SetProperty(ref _loadingMarkerOffset, value >= 0 ? value : 0);
            if (MarkerOffset == long.MaxValue) SetSignalMarkerValues(_loadingMarkerOffset);
        }
    }

    public string MarkerTextOriginal
    {
        get
        {
            if (LoadingMarkerOffset != long.MaxValue)
            {
                if (MarkerOffset != long.MaxValue) return $"{MarkerOffset} {TimeScaleUnit}";
                return "?";
            }

            if (SecondMarkerOffset == long.MaxValue)
            {
                if (MarkerOffset != long.MaxValue) return $"{MarkerOffset} {TimeScaleUnit}";
                return "?";
            }

            if (MarkerOffset == long.MaxValue) return "?";
            var dist = SecondMarkerOffset - MarkerOffset;
            return (dist > 0 ? "+" : "") + $"{dist} {TimeScaleUnit}";
        }
    }

    public string MarkerText
    {
        get
        {
            if (MarkerOffset != long.MaxValue &&
                (LoadingMarkerOffset != long.MaxValue || SecondMarkerOffset == long.MaxValue))
                return TimeHelper.FormatTime(MarkerOffset, TimeScale, ViewPortWidth);

            if (MarkerOffset == long.MaxValue) return "?";

            var dist = SecondMarkerOffset - MarkerOffset;
            return (dist > 0 ? "+" : "") + TimeHelper.FormatTime(dist, TimeScale, ViewPortWidth);
        }
    }

    public string CursorText => TimeHelper.FormatTime(CursorOffset, TimeScale, ViewPortWidth);

    /// <summary>
    ///     Updates the values at the marker. Call this after values were loaded.
    /// </summary>
    public void RefreshMarkerValues()
    {
        SetSignalMarkerValues(MarkerOffset);
    }

    private void SetSignalMarkerValues(long offset)
    {
        foreach (var s in Signals) SetSignalMarkerValue(s, offset);
        ObjectView.SetTime(offset);
    }

    private void SetSignalMarkerValue(WaveModel model, long offset)
    {
        model.MarkerValue = SignalConverter.ConvertSignal(model.Signal.GetValueFromOffset(offset) ?? StdLogic.U, model);
    }

    public void ZoomIn()
    {
        ZoomLevel++;
    }

    public void ZoomOut()
    {
        ZoomLevel--;
    }

    public void ResetView()
    {
        ZoomLevel = 0;
        Offset = 0;
    }

    public void XOffsetPlus()
    {
        var plus = (long)(Max / ZoomMultiply / 10);
        Offset += plus >= 1 ? plus : 1;
    }

    public void XOffsetMinus()
    {
        var minus = (long)(Max / ZoomMultiply / 10);
        Offset -= minus >= 1 ? minus : 1;
    }

    public WaveModel AddSignal(IVcdSignal signal)
    {
        var waveModel = new WaveModel(signal, WaveColors[RootSignals.Count() % WaveColors.Length]);
        Signals.Add(waveModel);
        InitializeModel(waveModel);
        return waveModel;
    }

    private void InitializeModel(WaveModel model)
    {
        model.WhenValueChanged(x => x.DataType).Subscribe(dataType =>
        {
            SetSignalMarkerValue(model, MarkerOffset);
            if (ObjectView.Model == model) ObjectView.Refresh();

            foreach (var child in model.Children ?? [])
                if (child.AvailableDataTypes.Contains(dataType))
                    child.DataType = dataType;
        });
    }

    /// <summary>
    ///     Removes a signal with its elements. A single element of a record or array can not be removed.
    /// </summary>
    public void RemoveSignal(WaveModel model)
    {
        if (!model.IsRoot) return;
        RemoveChildRows(model);
        Signals.Remove(model);
    }

    /// <summary>
    ///     Shows or hides the elements of a record or array below its row.
    /// </summary>
    public void ToggleExpanded(WaveModel model)
    {
        if (!model.CanExpand || !Signals.Contains(model)) return;

        model.IsExpanded = !model.IsExpanded;
        if (model.IsExpanded) InsertChildRows(model);
        else RemoveChildRows(model);
    }

    private void InsertChildRows(WaveModel model)
    {
        if (model.Children == null)
        {
            model.Children = ((VcdCompositeSignal)model.Signal).Elements
                .Select(x => new WaveModel(x.Signal, model.WaveBrush, model, x.Label)).ToArray();
            foreach (var child in model.Children)
            {
                if (child.AvailableDataTypes.Contains(model.DataType) && child.Signal.Type != VcdLineType.Real)
                    child.DataType = model.DataType;
                InitializeModel(child);
            }
        }

        var index = Signals.IndexOf(model) + 1;
        foreach (var child in model.Children)
        {
            SetSignalMarkerValue(child, MarkerOffset);
            Signals.Insert(index, child);
            if (child.IsExpanded) InsertChildRows(child);
            index += GetRowCount(child);
        }
    }

    private void RemoveChildRows(WaveModel model)
    {
        var index = Signals.IndexOf(model);
        if (index < 0) return;
        for (var i = index + GetRowCount(model) - 1; i > index; i--) Signals.RemoveAt(i);
    }

    /// <summary>
    ///     Returns the number of rows of a signal, including its visible elements.
    /// </summary>
    private int GetRowCount(WaveModel model)
    {
        var index = Signals.IndexOf(model);
        var end = index + 1;
        while (end < Signals.Count && Signals[end].Level > model.Level) end++;
        return end - index;
    }

    /// <summary>
    ///     Moves a signal with its elements to the position of <paramref name="target" />.
    /// </summary>
    public void MoveSignal(WaveModel model, WaveModel target)
    {
        while (target.Parent != null) target = target.Parent;
        if (!model.IsRoot || model == target) return;

        var sourceIndex = Signals.IndexOf(model);
        var targetIndex = Signals.IndexOf(target);
        if (sourceIndex < 0 || targetIndex < 0) return;

        var count = GetRowCount(model);
        if (sourceIndex < targetIndex)
        {
            var end = targetIndex + GetRowCount(target) - 1;
            for (var i = 0; i < count; i++) Signals.Move(sourceIndex, end);
        }
        else
        {
            for (var i = 0; i < count; i++) Signals.Move(sourceIndex + i, targetIndex + i);
        }
    }

    /// <summary>
    ///     Opens the object view with a record or array.
    /// </summary>
    public void ShowInObjectView(WaveModel model)
    {
        IsObjectViewVisible = true;
        ObjectView.Model = model;
    }

    private void UpdateObjectView()
    {
        if (!IsObjectViewVisible) return;

        // Keeps the last record or array when another signal is selected
        var model = SelectedSignal is { IsComposite: false } ? SelectedSignal.Parent : SelectedSignal;
        if (model != null && !Signals.Contains(model)) model = null;
        ObjectView.Model = model ?? ObjectView.Model ?? Signals.FirstOrDefault(x => x.IsComposite);
    }

    /// <summary>
    ///     Returns the selected signals if <paramref name="model" /> is part of the selection, otherwise only
    ///     <paramref name="model" />.
    /// </summary>
    public IReadOnlyList<WaveModel> GetTargetSignals(WaveModel? model)
    {
        if (model != null && !SelectedSignals.Contains(model)) return [model];
        return SelectedSignals.ToArray();
    }

    public void RemoveSignals(WaveModel? model)
    {
        foreach (var target in GetTargetSignals(model)) RemoveSignal(target);
    }

    public void SetDataType(WaveDataType dataType)
    {
        foreach (var target in SelectedSignals.Where(x => x.AvailableDataTypes.Contains(dataType)))
            target.DataType = dataType;
    }

    public void ToggleAutomaticFixedPointShift(WaveModel model)
    {
        var enable = !model.AutomaticFixedPointShift;
        foreach (var target in GetTargetSignals(model)) target.AutomaticFixedPointShift = enable;
    }

    public async Task SpecifyFixedPointShiftDialogAsync(Control owner)
    {
        if (owner.DataContext is not WaveModel model) return;

        var result = await ContainerLocator.Container.Resolve<IWindowService>().ShowInputAsync(
            "Fixed point shift", "Specify fixed point shift", MessageBoxIcon.Info,
            model.FixedPointShift.ToString(), TopLevel.GetTopLevel(owner) as Window);

        if (result == null || !int.TryParse(result, out var shift)) return;

        foreach (var target in GetTargetSignals(model))
        {
            target.AutomaticFixedPointShift = false;
            target.FixedPointShift = shift;
        }
    }

    public async Task EditSeparatorDialogAsync(Control owner)
    {
        if (owner.DataContext is not WaveModel model) return;

        var result = await ContainerLocator.Container.Resolve<IWindowService>().ShowInputAsync(
            "Separator", "Separator label (optional)", MessageBoxIcon.Info,
            model.SeparatorLabel ?? string.Empty, TopLevel.GetTopLevel(owner) as Window);

        if (result != null) model.SeparatorLabel = result.Trim();
    }

    public void RemoveSeparators(WaveModel model)
    {
        foreach (var target in GetTargetSignals(model)) target.SeparatorLabel = null;
    }

    public void ClearSecondMarker()
    {
        SecondMarkerOffset = long.MaxValue;
    }

    public void JumpToNextEdge()
    {
        JumpToEdge(true);
    }

    public void JumpToPreviousEdge()
    {
        JumpToEdge(false);
    }

    /// <summary>
    ///     Moves the marker to the closest value change of the selected signals (all signals if none is selected).
    /// </summary>
    public void JumpToEdge(bool forward)
    {
        var signals = (SelectedSignals.Count > 0 ? SelectedSignals : Signals).Select(x => x.Signal);
        var start = MarkerOffset != long.MaxValue ? MarkerOffset : Offset;

        if (SignalEdgeHelper.FindEdge(signals, start, forward) is not { } edge) return;

        MarkerOffset = edge;

        if (edge < Offset || edge > Offset + ViewPortWidth) Offset = edge - ViewPortWidth / 2;
    }
}