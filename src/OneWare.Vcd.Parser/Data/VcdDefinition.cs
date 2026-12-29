namespace OneWare.Vcd.Parser.Data;

public class VcdDefinition : IScopeHolder
{
    public List<long> ChangeTimes { get; } = new();
    public long TimeScale { get; set; } = 1; // 1 = 1 FS
    public Dictionary<string, IVcdSignal> SignalRegister { get; } = new();

    /// <summary>
    ///     Protects <see cref="ChangeTimes" /> and the values of all signals while a file is loading.
    /// </summary>
    internal Lock DataLock { get; init; } = new();

    /// <summary>
    ///     Is increased when changes are added to the signals.
    /// </summary>
    internal int DataRevision { get; set; }

    public IScopeHolder? Parent => null;
    public List<VcdScope> Scopes { get; } = new();
    public List<IVcdSignal> Signals { get; } = new();

    /// <summary>
    ///     Returns the last time that is loaded. Can be used while the file is loading.
    /// </summary>
    public long? GetLastChangeTime()
    {
        lock (DataLock)
        {
            return ChangeTimes.Count > 0 ? ChangeTimes[^1] : null;
        }
    }
}