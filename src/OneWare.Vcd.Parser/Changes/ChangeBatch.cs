using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using OneWare.Vcd.Parser.Data;

namespace OneWare.Vcd.Parser.Changes;

/// <summary>
///     Value changes of all signals for a part of a file. A batch is filled without locks and then appended to the signals
///     at once, so batches of different parts can be filled in parallel.
/// </summary>
internal sealed class ChangeBatch(VcdSignalBase[] signals)
{
    /// <summary>
    ///     Time index of changes that belong to the last time of the previous batch.
    /// </summary>
    private const int PreviousTime = -1;

    private readonly ChangeBuffer?[] _buffers = new ChangeBuffer?[signals.Length];
    private readonly List<long> _times = [];
    private readonly List<int> _usedSignals = [];

    public int TimeIndex { get; private set; } = PreviousTime;

    public void SetTime(long time)
    {
        if (_times.Count > 0 && _times[^1] == time) return;
        _times.Add(time);
        TimeIndex = _times.Count - 1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ChangeBuffer GetBuffer(int signalIndex)
    {
        var buffer = _buffers[signalIndex] ??= signals[signalIndex].CreateBuffer();
        if (buffer.Count == 0) _usedSignals.Add(signalIndex);
        return buffer;
    }

    /// <summary>
    ///     Appends all changes to the signals and clears this batch.
    /// </summary>
    public void Commit(VcdDefinition definition)
    {
        lock (definition.DataLock)
        {
            var changeTimes = definition.ChangeTimes;

            // Some simulators write initial values before the first time
            if (changeTimes.Count == 0 && _usedSignals.Any(x => _buffers[x]!.Times[0] == PreviousTime))
                changeTimes.Add(0);

            var previousIndex = changeTimes.Count - 1;
            var newTimes = CollectionsMarshal.AsSpan(_times);
            var firstIndex = changeTimes.Count;
            if (newTimes.Length > 0 && previousIndex >= 0 && changeTimes[previousIndex] == newTimes[0])
            {
                firstIndex--;
                newTimes = newTimes[1..];
            }

            changeTimes.AddRange(newTimes);

            foreach (var index in _usedSignals)
            {
                signals[index].Append(_buffers[index]!, firstIndex, previousIndex);
                _buffers[index]!.Clear();
            }

            definition.DataRevision++;
        }

        _usedSignals.Clear();
        _times.Clear();
        TimeIndex = PreviousTime;
    }
}
