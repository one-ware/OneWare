using OneWare.Vcd.Parser.Changes;

namespace OneWare.Vcd.Parser.Data;

/// <summary>
///     A logic vector that stores its values packed. Values are returned as <see cref="StdLogic" /> arrays, like
///     <see cref="VcdSignal{T}" /> does it.
/// </summary>
public sealed class VcdVectorSignal : VcdSignalBase
{
    private const int MaxChunkBytes = 1 << 20;

    // Chunks avoid the size limit of arrays, and copying everything when the storage grows.
    private readonly List<byte[]> _chunks = [];
    private readonly int _stride;
    private readonly int _valuesPerChunk;
    private int _count;

    public VcdVectorSignal(List<long> changeTimes, VcdLineType type, int bitWidth, string id, string name,
        Lock? parseLock = null) : base(changeTimes, type, bitWidth, id, name, parseLock)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(bitWidth, 1);
        _stride = LogicPacking.GetStride(bitWidth);
        _valuesPerChunk = Math.Max(1, MaxChunkBytes / _stride);
    }

    public override Type ValueType => typeof(StdLogic[]);

    public override void AddChange(int timeIndex, dynamic change)
    {
        var values = (StdLogic[])change;
        if (values.Length != BitWidth)
            throw new ArgumentException($"Expected {BitWidth} values, but got {values.Length}", nameof(change));

        var packed = new byte[_stride];
        LogicPacking.PackLogic(values, packed);
        lock (DataLock)
        {
            if (_count > 0 && GetPacked(_count - 1).SequenceEqual(packed)) return;
            ChangeTimeOffsets.Add(timeIndex);
            AppendPacked(packed);
        }
    }

    public override void AddChanges(IVcdSignal signal)
    {
        lock (DataLock)
        {
            if (signal is not VcdVectorSignal s || s.BitWidth != BitWidth) return;
            var offset = ChangeTimes.Count;
            foreach (var off in s.ChangeTimeOffsets) ChangeTimeOffsets.Add(off + offset);
            for (var i = 0; i < s._count; i++) AppendPacked(s.GetPacked(i));
        }
    }

    public override void RemoveChangeAtIndex(int changeTimeIndex)
    {
        lock (DataLock)
        {
            var index = ChangeTimeOffsets.IndexOf(changeTimeIndex);
            if (index < 0) return;
            ChangeTimeOffsets.RemoveAt(index);
            for (var i = index + 1; i < _count; i++) GetPacked(i).CopyTo(GetPacked(i - 1));
            _count--;
        }
    }

    public override void Clear()
    {
        lock (DataLock)
        {
            ChangeTimeOffsets.Clear();
            ChangeTimeOffsets.TrimExcess();
            _chunks.Clear();
            _count = 0;
        }
    }

    public override object? GetValueFromIndex(int index)
    {
        lock (DataLock)
        {
            return index < _count ? LogicPacking.Unpack(GetPacked(index), BitWidth) : null;
        }
    }

    public override IVcdSignal CloneEmpty()
    {
        return new VcdVectorSignal([], Type, BitWidth, Id, Name);
    }

    internal override ChangeBuffer CreateBuffer()
    {
        return new ChangeBuffer(ChangeKind.Vector, BitWidth);
    }

    internal override void Append(ChangeBuffer buffer, int firstTimeIndex, int previousTimeIndex)
    {
        var times = buffer.Times;
        var data = buffer.Data;

        if (_count > 0 && times.Length > 0 && GetPacked(_count - 1).SequenceEqual(data[.._stride]))
        {
            times = times[1..];
            data = data[_stride..];
        }

        AppendTimes(times, firstTimeIndex, previousTimeIndex);
        AppendPacked(data);
    }

    private Span<byte> GetPacked(int index)
    {
        var (chunk, position) = Math.DivRem(index, _valuesPerChunk);
        return _chunks[chunk].AsSpan(position * _stride, _stride);
    }

    private void AppendPacked(ReadOnlySpan<byte> data)
    {
        while (data.Length > 0)
        {
            var (chunkIndex, position) = Math.DivRem(_count, _valuesPerChunk);
            var values = Math.Min(data.Length / _stride, _valuesPerChunk - position);
            var requiredBytes = (position + values) * _stride;

            if (chunkIndex == _chunks.Count) _chunks.Add(new byte[requiredBytes]);
            var chunk = _chunks[chunkIndex];
            if (chunk.Length < requiredBytes)
            {
                var size = Math.Min(Math.Max(requiredBytes, chunk.Length * 2), _valuesPerChunk * _stride);
                Array.Resize(ref chunk, size);
                _chunks[chunkIndex] = chunk;
            }

            var bytes = values * _stride;
            data[..bytes].CopyTo(chunk.AsSpan(position * _stride));
            data = data[bytes..];
            _count += values;
        }
    }
}
