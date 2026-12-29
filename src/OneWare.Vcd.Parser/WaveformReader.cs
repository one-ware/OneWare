using OneWare.Vcd.Parser.Data;
using OneWare.Vcd.Parser.Fst;
using OneWare.Vcd.Parser.Ghw;

namespace OneWare.Vcd.Parser;

public static class WaveformReader
{
    /// <summary>
    ///     Returns the reader for a VCD, FST or GHW file. The format is detected by the content, because simulators write
    ///     the format that is selected and not the one that fits to the file name.
    /// </summary>
    public static IWaveformReader Open(string path)
    {
        Span<byte> header = stackalloc byte[16];
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            header = header[..stream.ReadAtLeast(header, header.Length, false)];
        }

        if (GhwReader.IsGhw(header)) return new GhwReader(path);
        if (FstReader.IsFst(header)) return new FstReader(path);
        return new VcdReader(path);
    }

    private sealed class VcdReader(string path) : IWaveformReader
    {
        private VcdFile? _file;

        public bool SupportsLive => true;

        public VcdFile ReadDefinition()
        {
            return _file = VcdParser.ParseVcdDefinition(path);
        }

        public Task<long?> FindLastTimeAsync()
        {
            return VcdParser.TryFindLastTime(path);
        }

        public Task ReadSignalsAsync(IProgress<int>? progress, int threads, bool live,
            CancellationToken cancellationToken)
        {
            var file = _file ?? throw new InvalidOperationException("The definition is not loaded");
            return VcdParser.ReadSignalsAsync(path, file, progress, threads, live, cancellationToken);
        }

        public Task LoadSignalsAsync(IReadOnlyCollection<IVcdSignal> signals, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }
}
