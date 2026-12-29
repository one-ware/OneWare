using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;
using OneWare.Vcd.Parser.Changes;
using OneWare.Vcd.Parser.Data;

namespace OneWare.Vcd.Parser;

public static partial class VcdParser
{
    /// <summary>
    ///     Size of the parts that are parsed at once. Values appear in the viewer after each part.
    /// </summary>
    internal const int DefaultPartSize = 4 * 1024 * 1024;

    private const int LiveWaitMilliseconds = 100;

    [GeneratedRegex("(\\d+)\\s?(s|ms|us|ns|ps|fs)")]
    private static partial Regex TimeScaleRegex();

    public static VcdFile ParseVcdDefinition(string path, Lock? parseLock = null)
    {
        using var stream = OpenRead(path);
        return ReadDefinition(stream, parseLock);
    }

    public static Task ReadSignalsAsync(string path, VcdFile vcdFile,
        IProgress<(int thread, int progress)> progress, CancellationToken cancellationToken, int threads,
        object? parseLock = null)
    {
        // The parts are not bound to a thread anymore, so all threads have the same progress
        var totalProgress = new DelegateProgress(x =>
        {
            for (var i = 0; i < threads; i++) progress.Report((i, x));
        });
        return ReadSignalsAsync(path, vcdFile, totalProgress, threads, false, cancellationToken);
    }

    /// <summary>
    ///     Reads all value changes. The signals can be used while this is running.
    /// </summary>
    /// <param name="path">Path of the VCD file</param>
    /// <param name="vcdFile">Result of <see cref="ParseVcdDefinition" /> for the same file</param>
    /// <param name="progress">Receives the progress in percent</param>
    /// <param name="threads">Number of parts that are parsed at the same time</param>
    /// <param name="live">
    ///     Set this if a simulator is still writing the file. The end is only accepted if no data was added for a short
    ///     time, and <paramref name="threads" /> is ignored.
    /// </param>
    /// <param name="cancellationToken">Stops the loading</param>
    public static Task ReadSignalsAsync(string path, VcdFile vcdFile, IProgress<int>? progress, int threads, bool live,
        CancellationToken cancellationToken)
    {
        return ReadSignalsAsync(path, vcdFile, progress, threads, live, DefaultPartSize, cancellationToken);
    }

    internal static Task ReadSignalsAsync(string path, VcdFile vcdFile, IProgress<int>? progress, int threads, bool live,
        int partSize, CancellationToken cancellationToken)
    {
        return Task.Run(async () =>
        {
            var signals = GetSignals(vcdFile);
            var parser = new VcdChangeParser(new VcdIdTable(vcdFile.Definition.SignalRegister.Keys));

            if (threads > 1 && !live)
                await ReadParallelAsync(path, vcdFile, parser, signals, progress, threads, partSize, cancellationToken);
            else
                await ReadSequentialAsync(path, vcdFile, parser, signals, progress, live, partSize, cancellationToken);

            progress?.Report(100);
        }, cancellationToken);
    }

    public static Task<VcdFile> ParseVcdAsync(string path)
    {
        return Task.Run(() => ParseVcd(path));
    }

    public static VcdFile ParseVcd(string path)
    {
        var vcdFile = ParseVcdDefinition(path);
        ReadSignalsAsync(path, vcdFile, null, 1, false, CancellationToken.None).GetAwaiter().GetResult();
        return vcdFile;
    }

    private static FileStream OpenRead(string path)
    {
        // The buffers used here are larger than the one of the stream
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
    }

    private static VcdSignalBase[] GetSignals(VcdFile vcdFile)
    {
        return vcdFile.Definition.SignalRegister.Values.Cast<VcdSignalBase>().ToArray();
    }

    private static async Task ReadSequentialAsync(string path, VcdFile vcdFile, VcdChangeParser parser,
        VcdSignalBase[] signals, IProgress<int>? progress, bool live, int partSize, CancellationToken cancellationToken)
    {
        await using var stream = OpenRead(path);
        stream.Seek(vcdFile.DefinitionParseEndPosition, SeekOrigin.Begin);

        var batch = new ChangeBatch(signals);
        var buffer = new byte[partSize];
        var length = 0;
        var waited = false;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (length == buffer.Length) Array.Resize(ref buffer, checked(buffer.Length * 2));
            var read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken);

            if (read == 0)
            {
                if (!live || waited)
                {
                    parser.ParseLastLine(buffer.AsSpan(0, length), batch);
                    batch.Commit(vcdFile.Definition);
                    return;
                }

                waited = true;
                await Task.Delay(LiveWaitMilliseconds, cancellationToken);
                continue;
            }

            waited = false;
            var searchStart = length;
            length += read;

            var lineEnd = buffer.AsSpan(searchStart, read).LastIndexOf((byte)'\n');
            if (lineEnd < 0) continue;

            var complete = searchStart + lineEnd + 1;
            parser.Parse(buffer.AsSpan(0, complete), batch);
            batch.Commit(vcdFile.Definition);

            buffer.AsSpan(complete, length - complete).CopyTo(buffer);
            length -= complete;

            progress?.Report(GetPercent(stream.Position, vcdFile.DefinitionParseEndPosition, stream.Length));
        }
    }

    private static async Task ReadParallelAsync(string path, VcdFile vcdFile, VcdChangeParser parser,
        VcdSignalBase[] signals, IProgress<int>? progress, int threads, int partSize,
        CancellationToken cancellationToken)
    {
        await using var stream = OpenRead(path);
        var file = stream.SafeFileHandle;
        var start = vcdFile.DefinitionParseEndPosition;
        var end = stream.Length;

        var freeBatches = new Stack<ChangeBatch>();
        var running = new Queue<Task<ChangeBatch>>();
        var next = start;

        try
        {
            while (next < end || running.Count > 0)
            {
                while (next < end && running.Count < threads)
                {
                    var partStart = next;
                    var partEnd = Math.Min(partStart + partSize, end);
                    if (!freeBatches.TryPop(out var batch)) batch = new ChangeBatch(signals);

                    running.Enqueue(Task.Run(() =>
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        ParsePart(file, partStart, partEnd, partStart == start, end, parser, batch);
                        return batch;
                    }, cancellationToken));
                    next = partEnd;
                }

                // Parts finish in any order, but have to be appended in the order of the file
                var finished = await running.Peek();
                _ = running.Dequeue();
                finished.Commit(vcdFile.Definition);
                freeBatches.Push(finished);

                progress?.Report(GetPercent(next - (long)running.Count * partSize, start, end));
            }
        }
        finally
        {
            // The file must stay open until nothing reads from it anymore
            await Task.WhenAll(running).ContinueWith(_ => { }, CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    /// <summary>
    ///     Parses all lines that start between <paramref name="start" /> and <paramref name="end" />.
    /// </summary>
    private static void ParsePart(SafeFileHandle file, long start, long end, bool isFirst, long fileEnd,
        VcdChangeParser parser, ChangeBatch batch)
    {
        // Include the character before the part, to see if a line starts exactly at the beginning of the part
        if (!isFirst) start--;

        var buffer = new byte[end - start + 1024];
        var length = ReadFully(file, buffer.AsSpan(0, (int)(end - start)), start);

        var lineStart = 0;
        if (!isFirst)
        {
            lineStart = buffer.AsSpan(0, length).IndexOf((byte)'\n') + 1;
            // The whole part is inside of a line that belongs to a previous part
            if (lineStart == 0) return;
        }

        // Read the rest of the last line
        var lineEnd = length;
        if (length > 0 && buffer[length - 1] != '\n')
            while (true)
            {
                if (length == buffer.Length) Array.Resize(ref buffer, checked(buffer.Length * 2));
                var available = (int)Math.Min(buffer.Length - length, fileEnd - start - length);
                var read = available > 0 ? ReadFully(file, buffer.AsSpan(length, available), start + length) : 0;
                if (read == 0)
                {
                    lineEnd = Math.Max(lineStart, buffer.AsSpan(0, length).LastIndexOf((byte)'\n') + 1);
                    parser.Parse(buffer.AsSpan(lineStart, lineEnd - lineStart), batch);
                    parser.ParseLastLine(buffer.AsSpan(lineEnd, length - lineEnd), batch);
                    return;
                }

                var newLine = buffer.AsSpan(length, read).IndexOf((byte)'\n');
                length += read;
                if (newLine < 0) continue;
                lineEnd = length - read + newLine + 1;
                break;
            }

        parser.Parse(buffer.AsSpan(lineStart, lineEnd - lineStart), batch);
    }

    private static int ReadFully(SafeFileHandle file, Span<byte> buffer, long position)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = RandomAccess.Read(file, buffer[total..], position + total);
            if (read == 0) break;
            total += read;
        }

        return total;
    }

    private static int GetPercent(long position, long start, long end)
    {
        return end > start ? (int)Math.Clamp((position - start) * 100 / (end - start), 0, 100) : 100;
    }

    private static VcdFile ReadDefinition(Stream stream, Lock? parseLock)
    {
        var definition = new VcdDefinition { DataLock = parseLock ?? new Lock() };
        IScopeHolder currentScope = definition;
        string? keyWord = null;
        var words = new List<string>();
        var reader = new VcdDefinitionReader(stream);

        while (reader.ReadWord() is { } word)
        {
            if (keyWord == null)
            {
                // Names can start with $ too, so this is only a keyword at the beginning of a command
                if (word.StartsWith('$') && word != "$end") keyWord = word;
                words.Clear();
                continue;
            }

            if (word != "$end")
            {
                words.Add(word);
                continue;
            }

            switch (keyWord)
            {
                case "$timescale":
                    definition.TimeScale = ParseTimeScale(string.Join(' ', words));
                    break;
                case "$var" when words.Count >= 4:
                    AddSignal(definition, currentScope, words);
                    break;
                case "$scope":
                    var newScope = new VcdScope(currentScope, string.Join(' ', words));
                    currentScope.Scopes.Add(newScope);
                    currentScope = newScope;
                    break;
                case "$upscope":
                    currentScope = currentScope.Parent ?? throw new Exception("Invalid VCD Definition");
                    break;
            }

            if (keyWord == "$enddefinitions") break;
            keyWord = null;
        }

        return new VcdFile(definition) { DefinitionParseEndPosition = reader.Position };
    }

    private static void AddSignal(VcdDefinition definition, IScopeHolder scope, List<string> words)
    {
        var id = words[2];
        if (!definition.SignalRegister.TryGetValue(id, out var signal))
        {
            var type = ParseLineType(words[0]);
            if (!int.TryParse(words[1], out var bitWidth) || bitWidth < 1) bitWidth = 1;
            signal = CreateSignal(definition, type, bitWidth, id, words[3]);
            definition.SignalRegister.Add(id, signal);
        }

        scope.Signals.Add(signal);
    }

    /// <summary>
    ///     Creates the signal class that fits to the type. The signal is not added to the definition.
    /// </summary>
    internal static VcdSignalBase CreateSignal(VcdDefinition definition, VcdLineType type, int bitWidth, string id,
        string name, IReadOnlyList<VcdUnit>? units = null)
    {
        var times = definition.ChangeTimes;
        var dataLock = definition.DataLock;
        return type switch
        {
            VcdLineType.Real when bitWidth == 32 =>
                new VcdSignal<float>(times, type, bitWidth, id, name, dataLock),
            VcdLineType.Real => new VcdSignal<double>(times, type, 64, id, name, dataLock),
            VcdLineType.String => new VcdSignal<string>(times, type, 1, id, name, dataLock),
            _ when bitWidth == 1 => new VcdSignal<StdLogic>(times, type, bitWidth, id, name, dataLock),
            _ => new VcdVectorSignal(times, type, bitWidth, id, name, dataLock) { Units = units ?? [] }
        };
    }

    private static VcdLineType ParseLineType(string type)
    {
        return type.ToLowerInvariant() switch
        {
            "reg" => VcdLineType.Reg,
            "integer" or "int" or "shortint" or "longint" or "byte" => VcdLineType.Integer,
            "vector" => VcdLineType.Vector,
            "real" or "realtime" or "real_parameter" or "shortreal" => VcdLineType.Real,
            "event" => VcdLineType.Event,
            "parameter" => VcdLineType.Parameter,
            "string" => VcdLineType.String,
            _ => VcdLineType.Wire // tri, wand, logic, bit, supply0, ...
        };
    }

    private static long ParseTimeScale(string ts)
    {
        var match = TimeScaleRegex().Match(ts);

        if (!match.Success) throw new Exception("Invalid time scale definition");
        var time = match.Groups[1].Value;
        var unit = match.Groups[2].Value;

        return unit switch
        {
            "fs" => long.Parse(time),
            "ps" => long.Parse(time) * 1000,
            "ns" => long.Parse(time) * 1000_000,
            "us" => long.Parse(time) * 1000_000_000,
            "ms" => long.Parse(time) * 1000_000_000_000,
            "s" => long.Parse(time) * 1000_000_000_000_000,
            _ => throw new Exception("Invalid time scale unit")
        };
    }

    public static async Task<long?> TryFindLastTime(string path, int backOffset = 64 * 1024)
    {
        await using var stream = OpenRead(path);
        return await TryFindLastTime(stream, backOffset);
    }

    public static async Task<long?> TryFindLastTime(Stream stream, int backOffset = 64 * 1024)
    {
        const int maxBackOffset = 16 * 1024 * 1024;

        while (true)
        {
            var start = Math.Max(0, stream.Length - backOffset);
            var buffer = new byte[stream.Length - start];
            stream.Seek(start, SeekOrigin.Begin);
            var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, false);

            if (FindLastTime(buffer.AsSpan(0, length), start == 0) is { } time) return time;

            // There can be a lot of changes after the last time
            if (start == 0 || backOffset >= maxBackOffset) return null;
            backOffset = Math.Min(maxBackOffset, backOffset * 16);
        }
    }

    private static long? FindLastTime(ReadOnlySpan<byte> data, bool isFileStart)
    {
        // Incomplete lines are ignored, the time could be cut off
        var end = data.LastIndexOf((byte)'\n');

        while (end > 0)
        {
            var start = data[..end].LastIndexOf((byte)'\n') + 1;
            if (start == 0 && !isFileStart) return null;

            var line = data[start..end].TrimEnd((byte)'\r');
            if (line.Length > 1 && line[0] == '#' && long.TryParse(line[1..], out var time)) return time;
            end = start - 1;
        }

        return null;
    }

    /// <summary>
    ///     Unlike <see cref="Progress{T}" />, this reports directly and in order.
    /// </summary>
    private sealed class DelegateProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value)
        {
            report(value);
        }
    }
}
