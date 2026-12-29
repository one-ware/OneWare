using System.Runtime.InteropServices;
using OneWare.Vcd.Parser.Changes;

namespace OneWare.Vcd.Parser.Data;

/// <summary>
///     Common part of all signals: description and the times at which the value changes.
/// </summary>
public abstract class VcdSignalBase : IVcdSignal
{
    private protected readonly List<int> ChangeTimeOffsets = [];
    private protected readonly Lock DataLock;

    private protected VcdSignalBase(List<long> changeTimes, VcdLineType type, int bitWidth, string id, string name,
        Lock? dataLock)
    {
        ChangeTimes = changeTimes;
        Type = type;
        BitWidth = bitWidth;
        Id = id;
        Name = name;
        DataLock = dataLock ?? new Lock();
    }

    public List<long> ChangeTimes { get; }

    /// <summary>
    ///     Units of the values, from the smallest to the largest. Is empty if the values have no unit.
    /// </summary>
    public IReadOnlyList<VcdUnit> Units { get; internal init; } = [];

    /// <summary>
    ///     Indices of the change times. The caller holds the lock.
    /// </summary>
    internal List<int> TimeIndices => ChangeTimeOffsets;

    public abstract Type ValueType { get; }
    public VcdLineType Type { get; }
    public int BitWidth { get; }
    public string Id { get; }
    public string Name { get; }

    public event EventHandler? RequestRedraw;

    public abstract void AddChange(int timeIndex, dynamic change);
    public abstract void AddChanges(IVcdSignal signal);
    public abstract void RemoveChangeAtIndex(int changeTimeIndex);
    public abstract void Clear();
    public abstract object? GetValueFromIndex(int index);
    public abstract IVcdSignal CloneEmpty();

    /// <summary>
    ///     Returns the index of the last change at or before <paramref name="offset" />, or a negative number if there is
    ///     none.
    /// </summary>
    public int FindIndex(long offset)
    {
        lock (DataLock)
        {
            var lower = 0;
            var upper = ChangeTimeOffsets.Count - 1;
            while (lower <= upper)
            {
                var middle = lower + (upper - lower) / 2;
                if (ChangeTimes[ChangeTimeOffsets[middle]] <= offset) lower = middle + 1;
                else upper = middle - 1;
            }

            return lower - 1;
        }
    }

    public object? GetValueFromOffset(long offset)
    {
        var index = FindIndex(offset);
        return index >= 0 ? GetValueFromIndex(index) : GetDefaultValue();
    }

    public long GetChangeTimeFromIndex(int index)
    {
        lock (DataLock)
        {
            return index < ChangeTimeOffsets.Count ? ChangeTimes[ChangeTimeOffsets[index]] : long.MaxValue;
        }
    }

    public void Invalidate()
    {
        RequestRedraw?.Invoke(null, EventArgs.Empty);
    }

    private protected virtual object? GetDefaultValue()
    {
        return null;
    }

    internal abstract ChangeBuffer CreateBuffer();

    /// <summary>
    ///     Appends the buffered changes. <paramref name="firstTimeIndex" /> is the index of the first time of the buffer,
    ///     negative times in the buffer refer to <paramref name="previousTimeIndex" />. The caller holds the lock.
    /// </summary>
    internal abstract void Append(ChangeBuffer buffer, int firstTimeIndex, int previousTimeIndex);

    private protected void AppendTimes(ReadOnlySpan<int> times, int firstTimeIndex, int previousTimeIndex)
    {
        var start = ChangeTimeOffsets.Count;
        CollectionsMarshal.SetCount(ChangeTimeOffsets, start + times.Length);
        var target = CollectionsMarshal.AsSpan(ChangeTimeOffsets)[start..];
        for (var i = 0; i < times.Length; i++)
            target[i] = times[i] < 0 ? previousTimeIndex : firstTimeIndex + times[i];
    }
}
