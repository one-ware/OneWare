using OneWare.Vcd.Parser.Data;

namespace OneWare.Vcd.Parser;

/// <summary>
///     Reads one waveform file. Use <see cref="WaveformReader.Open" /> to get the reader for a file.
/// </summary>
public interface IWaveformReader
{
    /// <summary>
    ///     Whether the file can be read while a simulator is still writing it.
    /// </summary>
    bool SupportsLive { get; }

    /// <summary>
    ///     Reads scopes and signals, without values. Has to be called first.
    /// </summary>
    VcdFile ReadDefinition();

    /// <summary>
    ///     Returns the last time of the file, or <see langword="null" /> if it is not known before all values are read.
    /// </summary>
    Task<long?> FindLastTimeAsync();

    /// <summary>
    ///     Reads the values, or only the times if the format loads the values of a signal on demand.
    /// </summary>
    Task ReadSignalsAsync(IProgress<int>? progress, int threads, bool live, CancellationToken cancellationToken);

    /// <summary>
    ///     Loads the values of the given signals if the format loads them on demand. Has to be called for signals that are
    ///     shown. Does nothing for signals that are loaded already.
    /// </summary>
    Task LoadSignalsAsync(IReadOnlyCollection<IVcdSignal> signals, CancellationToken cancellationToken);
}
