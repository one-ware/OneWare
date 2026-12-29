using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using OneWare.Vcd.Parser.Data;
using OneWare.WaveFormViewer.Enums;
using OneWare.WaveFormViewer.Models;

namespace OneWare.WaveFormViewer.ViewModels;

/// <summary>
///     Shows all values of a record or array at one time. Records are shown as tree, arrays of simple values as table.
/// </summary>
public class ObjectViewModel : ObservableObject
{
    private const int DefaultColumns = 8;
    private const int MaxColumns = 64;
    private const double CharacterWidth = 7.5;

    private long _lastChange;
    private WaveModel? _model;
    private long _time = long.MaxValue;

    /// <summary>
    ///     The wave that is shown. Its data format is used for the values.
    /// </summary>
    public WaveModel? Model
    {
        get => _model;
        set
        {
            if (value is { IsComposite: false } || !SetProperty(ref _model, value)) return;

            Rows.Clear();
            TableRows = [];
            if (value?.Signal is VcdCompositeSignal signal)
            {
                IsTable = signal.IsArray && signal.Elements.All(x => x.Signal is not VcdCompositeSignal);
                if (IsTable) CreateTable(signal);
                else AddRows(signal, 0, 0);
            }

            OnPropertyChanged(nameof(IsTable));
            OnPropertyChanged(nameof(TableRows));
            OnPropertyChanged(nameof(HasModel));
            Refresh();
        }
    }

    public bool HasModel => Model != null;
    public bool IsTable { get; private set; }
    public ObservableCollection<ObjectRowModel> Rows { get; } = [];
    public IReadOnlyList<ObjectTableRow> TableRows { get; private set; } = [];

    public double CellWidth
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public void SetTime(long time)
    {
        _time = time;
        Refresh();
    }

    /// <summary>
    ///     Updates all values. Only the visible ones are read and converted.
    /// </summary>
    public void Refresh()
    {
        if (Model is not { Signal: VcdCompositeSignal signal }) return;

        var index = signal.FindIndex(_time);
        // At the first time everything changes
        _lastChange = index > 0 ? signal.GetChangeTimeFromIndex(index) : -1;

        if (IsTable) CellWidth = GetCellWidth(signal);

        foreach (var row in Rows) row.Refresh();
        foreach (var row in TableRows)
        foreach (var cell in row.Cells)
            cell.Refresh();
    }

    public void ToggleExpanded(ObjectRowModel row)
    {
        if (row.Signal is not VcdCompositeSignal signal) return;

        var index = Rows.IndexOf(row);
        if (index < 0) return;

        if (row.IsExpanded)
            while (index + 1 < Rows.Count && Rows[index + 1].Level > row.Level)
                Rows.RemoveAt(index + 1);
        else
            AddRows(signal, index + 1, row.Level + 1);

        row.IsExpanded = !row.IsExpanded;
    }

    internal string GetValue(IVcdSignal signal)
    {
        return Model == null ? "" : SignalConverter.ConvertElement(signal, _time, Model.DataType);
    }

    /// <summary>
    ///     Whether the signal is part of the last change of the record or array.
    /// </summary>
    internal bool IsChanged(IVcdSignal signal)
    {
        if (_lastChange < 0) return false;
        var index = signal.FindIndex(_time);
        return index >= 0 && signal.GetChangeTimeFromIndex(index) == _lastChange;
    }

    private void AddRows(VcdCompositeSignal signal, int index, int level)
    {
        foreach (var element in signal.Elements)
            Rows.Insert(index++, new ObjectRowModel(this, element.Label, element.Signal, level));
    }

    private void CreateTable(VcdCompositeSignal signal)
    {
        var columns = signal.RowLength is > 0 and <= MaxColumns ? signal.RowLength : DefaultColumns;
        TableRows = signal.Elements.Chunk(columns).Select(x => new ObjectTableRow(x[0].Label,
            x.Select(y => new ObjectRowModel(this, y.Label, y.Signal, 0)).ToArray())).ToArray();
    }

    private double GetCellWidth(VcdCompositeSignal signal)
    {
        var bits = signal.Elements[0].Signal.BitWidth;
        var characters = signal.Elements[0].Signal.Type switch
        {
            VcdLineType.String or VcdLineType.Real => 10,
            _ when bits == 1 => 1,
            _ => Model?.DataType switch
            {
                WaveDataType.Binary => bits,
                WaveDataType.Hex => (bits + 3) / 4,
                WaveDataType.Ascii => (bits + 7) / 8,
                _ => (int)Math.Ceiling(bits * Math.Log10(2)) + 1
            }
        };
        return Math.Clamp(characters * CharacterWidth + 10, 26, 260);
    }
}

public sealed class ObjectTableRow(string label, IReadOnlyList<ObjectRowModel> cells)
{
    /// <summary>
    ///     Label of the first cell.
    /// </summary>
    public string Label { get; } = label;

    public IReadOnlyList<ObjectRowModel> Cells { get; } = cells;
}
