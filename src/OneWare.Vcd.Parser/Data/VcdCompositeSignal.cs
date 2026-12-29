namespace OneWare.Vcd.Parser.Data;

/// <summary>
///     A field of a record or an element of an array.
/// </summary>
/// <param name="Label">Name without the name of the record or array, for example <c>valid</c> or <c>(3)</c></param>
public sealed record VcdCompositeElement(string Label, IVcdSignal Signal);

/// <summary>
///     Value of a <see cref="VcdCompositeSignal" /> at a time. The values of the elements are read when they are needed.
/// </summary>
public sealed record VcdCompositeValue(VcdCompositeSignal Signal, long Time);

/// <summary>
///     A record or array that consists of other signals. It has no own values and changes when one of its elements
///     changes.
/// </summary>
public sealed class VcdCompositeSignal : IVcdSignal
{
    private readonly VcdDefinition _definition;
    private readonly VcdSignalBase[] _leaves;
    private readonly int[] _mergedCounts;

    /// <summary>
    ///     Indices of the times at which any element changes.
    /// </summary>
    private readonly List<int> _timeIndices = [];

    private int _mergedRevision = -1;

    internal VcdCompositeSignal(VcdDefinition definition, string id, string name, bool isArray, int rowLength,
        IReadOnlyList<VcdCompositeElement> elements)
    {
        _definition = definition;
        Id = id;
        Name = name;
        IsArray = isArray;
        RowLength = rowLength;
        Elements = elements;
        _leaves = elements.SelectMany(x => x.Signal is VcdCompositeSignal composite
            ? composite._leaves
            : [(VcdSignalBase)x.Signal]).Distinct().ToArray();
        _mergedCounts = new int[_leaves.Length];
    }

    public bool IsArray { get; }

    /// <summary>
    ///     Length of the last dimension of an array with more than one dimension, otherwise 0.
    /// </summary>
    public int RowLength { get; }

    public IReadOnlyList<VcdCompositeElement> Elements { get; }

    public Type ValueType => typeof(VcdCompositeValue);
    public VcdLineType Type => VcdLineType.Composite;
    public string Name { get; }
    public string Id { get; }

    /// <summary>
    ///     Always 0, as the elements can have types without a width.
    /// </summary>
    public int BitWidth => 0;

    public event EventHandler? RequestRedraw;

    public int FindIndex(long offset)
    {
        lock (_definition.DataLock)
        {
            MergeNewChanges();
            var lower = 0;
            var upper = _timeIndices.Count - 1;
            while (lower <= upper)
            {
                var middle = lower + (upper - lower) / 2;
                if (_definition.ChangeTimes[_timeIndices[middle]] <= offset) lower = middle + 1;
                else upper = middle - 1;
            }

            return lower - 1;
        }
    }

    public long GetChangeTimeFromIndex(int index)
    {
        lock (_definition.DataLock)
        {
            MergeNewChanges();
            return index < _timeIndices.Count ? _definition.ChangeTimes[_timeIndices[index]] : long.MaxValue;
        }
    }

    public object GetValueFromIndex(int index)
    {
        return new VcdCompositeValue(this, GetChangeTimeFromIndex(index));
    }

    public object GetValueFromOffset(long offset)
    {
        return new VcdCompositeValue(this, offset);
    }

    public void Invalidate()
    {
        RequestRedraw?.Invoke(null, EventArgs.Empty);
    }

    public void AddChange(int timeIndex, dynamic change)
    {
        throw new NotSupportedException("Change the elements instead");
    }

    public void AddChanges(IVcdSignal signal)
    {
        throw new NotSupportedException("Change the elements instead");
    }

    public void RemoveChangeAtIndex(int changeTimeIndex)
    {
        throw new NotSupportedException("Change the elements instead");
    }

    public void Clear()
    {
        throw new NotSupportedException("Change the elements instead");
    }

    public IVcdSignal CloneEmpty()
    {
        throw new NotSupportedException("Clone the elements instead");
    }

    /// <summary>
    ///     Adds the changes that were loaded since the last call. New changes are never older than the existing ones.
    /// </summary>
    private void MergeNewChanges()
    {
        if (_mergedRevision == _definition.DataRevision) return;
        _mergedRevision = _definition.DataRevision;

        var first = _timeIndices.Count > 0 ? _timeIndices[^1] + 1 : 0;
        var isChanged = new bool[Math.Max(0, _definition.ChangeTimes.Count - first)];

        for (var i = 0; i < _leaves.Length; i++)
        {
            var indices = _leaves[i].TimeIndices;
            for (var j = _mergedCounts[i]; j < indices.Count; j++)
                if (indices[j] >= first)
                    isChanged[indices[j] - first] = true;
            _mergedCounts[i] = indices.Count;
        }

        for (var i = 0; i < isChanged.Length; i++)
            if (isChanged[i])
                _timeIndices.Add(first + i);
    }
}
