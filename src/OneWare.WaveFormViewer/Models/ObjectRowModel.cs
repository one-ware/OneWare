using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using OneWare.Vcd.Parser.Data;
using OneWare.WaveFormViewer.ViewModels;

namespace OneWare.WaveFormViewer.Models;

/// <summary>
///     An element of a record or array in the object view.
/// </summary>
public class ObjectRowModel(ObjectViewModel owner, string label, IVcdSignal signal, int level) : ObservableObject
{
    public string Label { get; } = label;
    public IVcdSignal Signal { get; } = signal;
    public int Level { get; } = level;
    public Thickness Indent => new(Level * WaveModel.IndentWidth, 0, 0, 0);
    public bool IsComposite => Signal is VcdCompositeSignal;

    public bool IsExpanded
    {
        get;
        set => SetProperty(ref field, value);
    }

    // Read by the view, so values of rows that are not visible are never converted
    public string Value => owner.GetValue(Signal);
    public bool IsChanged => owner.IsChanged(Signal);

    public void Refresh()
    {
        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(IsChanged));
    }
}
