using System.Runtime.InteropServices;
using OneWare.Vcd.Parser.Changes;

namespace OneWare.Vcd.Parser.Data;

public class VcdSignal<T> : VcdSignalBase
{
    private readonly List<T> _values = new();

    public VcdSignal(List<long> changeTimes, VcdLineType type, int bitWidth, string id, string name,
        Lock? parseLock = null) : base(changeTimes, type, bitWidth, id, name, parseLock)
    {
    }

    public override Type ValueType => typeof(T);

    public override void AddChange(int timeIndex, dynamic change)
    {
        lock (DataLock)
        {
            if (typeof(T).IsArray && _values.Count > 0)
                if (Enumerable.SequenceEqual(_values[^1], change))
                    return;
            ChangeTimeOffsets.Add(timeIndex);
            _values.Add((T)change);
        }
    }

    public override void AddChanges(IVcdSignal signal)
    {
        lock (DataLock)
        {
            if (signal is not VcdSignal<T> s) return;
            var offset = ChangeTimes.Count;
            foreach (var off in s.ChangeTimeOffsets) ChangeTimeOffsets.Add(off + offset);
            _values.AddRange(s._values);
        }
    }

    public override void RemoveChangeAtIndex(int changeTimeIndex)
    {
        lock (DataLock)
        {
            var changeTimeOffsetIndex = ChangeTimeOffsets.IndexOf(changeTimeIndex);
            if (changeTimeOffsetIndex < 0) return;
            ChangeTimeOffsets.RemoveAt(changeTimeOffsetIndex);
            _values.RemoveAt(changeTimeOffsetIndex);
        }
    }

    public override void Clear()
    {
        lock (DataLock)
        {
            ChangeTimeOffsets.Clear();
            ChangeTimeOffsets.TrimExcess();
            _values.Clear();
            _values.TrimExcess();
        }
    }

    public override object? GetValueFromIndex(int index)
    {
        lock (DataLock)
        {
            return index < _values.Count ? _values[index] : null;
        }
    }

    public override IVcdSignal CloneEmpty()
    {
        return new VcdSignal<T>(new List<long>(), Type, BitWidth, Id, Name);
    }

    private protected override object? GetDefaultValue()
    {
        return default(T);
    }

    internal override ChangeBuffer CreateBuffer()
    {
        var kind = _values switch
        {
            List<StdLogic> => ChangeKind.Logic,
            List<float> => ChangeKind.Float,
            List<double> => ChangeKind.Double,
            List<string> => ChangeKind.Text,
            _ => throw new NotSupportedException($"Values of type {typeof(T)} can not be loaded from a file")
        };
        return new ChangeBuffer(kind, BitWidth);
    }

    internal override void Append(ChangeBuffer buffer, int firstTimeIndex, int previousTimeIndex)
    {
        AppendTimes(buffer.Times, firstTimeIndex, previousTimeIndex);
        switch (_values)
        {
            case List<StdLogic> values:
                values.AddRange(MemoryMarshal.Cast<byte, StdLogic>(buffer.Data));
                break;
            case List<float> values:
                values.AddRange(MemoryMarshal.Cast<byte, float>(buffer.Data));
                break;
            case List<double> values:
                values.AddRange(MemoryMarshal.Cast<byte, double>(buffer.Data));
                break;
            case List<string> values:
                values.AddRange(buffer.Texts!);
                break;
        }
    }
}
