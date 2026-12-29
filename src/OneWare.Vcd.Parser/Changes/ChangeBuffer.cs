using System.Runtime.CompilerServices;

namespace OneWare.Vcd.Parser.Changes;

internal enum ChangeKind
{
    Logic,
    Vector,
    Float,
    Double,
    Text
}

/// <summary>
///     Collects value changes of one signal before they are appended to the signal in one step. Values are stored as raw
///     bytes, except for <see cref="ChangeKind.Text" />.
/// </summary>
internal sealed class ChangeBuffer
{
    private byte[] _data;
    private int[] _times = new int[4];

    public ChangeBuffer(ChangeKind kind, int bitWidth)
    {
        Kind = kind;
        BitWidth = bitWidth;
        Stride = kind switch
        {
            ChangeKind.Logic => 1,
            ChangeKind.Vector => LogicPacking.GetStride(bitWidth),
            ChangeKind.Float => sizeof(float),
            ChangeKind.Double => sizeof(double),
            _ => 0
        };
        _data = new byte[_times.Length * Stride];
        if (kind == ChangeKind.Text) Texts = [];
    }

    public ChangeKind Kind { get; }
    public int BitWidth { get; }
    public int Stride { get; }
    public int Count { get; private set; }
    public List<string>? Texts { get; }

    public ReadOnlySpan<int> Times => _times.AsSpan(0, Count);
    public ReadOnlySpan<byte> Data => _data.AsSpan(0, Count * Stride);

    /// <summary>
    ///     Adds a change and returns the memory for its value.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Span<byte> Add(int timeIndex)
    {
        var count = Count;
        if (count == _times.Length) Grow();
        _times[count] = timeIndex;
        Count = count + 1;
        return _data.AsSpan(count * Stride, Stride);
    }

    public void AddText(int timeIndex, string text)
    {
        Add(timeIndex);
        Texts!.Add(text);
    }

    /// <summary>
    ///     Removes the last change if it has the same value as the one before.
    /// </summary>
    public void DropLastIfUnchanged()
    {
        if (Count < 2) return;
        var last = _data.AsSpan((Count - 1) * Stride, Stride);
        if (last.SequenceEqual(_data.AsSpan((Count - 2) * Stride, Stride))) Count--;
    }

    public void RemoveLast()
    {
        Count--;
        Texts?.RemoveAt(Count);
    }

    public void Clear()
    {
        Count = 0;
        Texts?.Clear();
    }

    private void Grow()
    {
        var capacity = _times.Length * 2;
        Array.Resize(ref _times, capacity);
        if (Stride > 0) Array.Resize(ref _data, checked(capacity * Stride));
    }
}
