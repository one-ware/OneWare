using System.Buffers.Binary;
using System.Text;
using OneWare.Vcd.Parser.Changes;
using OneWare.Vcd.Parser.Data;

namespace OneWare.Vcd.Parser.Fst;

/// <summary>
///     Reads FST files, as written by GTKWave, Icarus Verilog, Verilator and GHDL. The values of a signal are only
///     decompressed when the signal is needed, because FST files can be many times larger when they are unpacked.
/// </summary>
internal sealed class FstReader(string path) : IWaveformReader
{
    private const int HeaderLength = 329;
    private const int VariableLength = 0;

    private readonly HashSet<IVcdSignal> _loadedSignals = [];
    private readonly SemaphoreSlim _loadLock = new(1);
    private readonly Dictionary<IVcdSignal, int> _signalHandles = new();
    private readonly List<ValueBlock> _valueBlocks = [];

    private long _endTime;
    private VcdFile? _file;
    private bool[] _isReal = [];
    private int[] _lengths = [];
    private bool _swapDoubles;
    private bool _timesLoaded;

    /// <summary>
    ///     Content of files that are compressed as a whole.
    /// </summary>
    private byte[]? _unpackedFile;

    public bool SupportsLive => false;

    private VcdFile File => _file ?? throw new InvalidOperationException("The definition is not loaded");

    public VcdFile ReadDefinition()
    {
        try
        {
            using var stream = OpenFile();
            return _file = ReadBlocks(stream);
        }
        catch (Exception e) when (IsDataException(e))
        {
            throw new InvalidDataException("The FST file is damaged or incomplete", e);
        }
    }

    public Task<long?> FindLastTimeAsync()
    {
        return Task.FromResult<long?>(_endTime);
    }

    public async Task ReadSignalsAsync(IProgress<int>? progress, int threads, bool live,
        CancellationToken cancellationToken)
    {
        await LoadSignalsAsync([], cancellationToken);
        progress?.Report(100);
    }

    public async Task LoadSignalsAsync(IReadOnlyCollection<IVcdSignal> signals, CancellationToken cancellationToken)
    {
        await _loadLock.WaitAsync(cancellationToken);
        try
        {
            await Task.Run(() =>
            {
                using var stream = OpenFile();
                LoadTimes(stream);

                var newSignals = signals.OfType<VcdSignalBase>()
                    .Where(x => _signalHandles.ContainsKey(x) && !_loadedSignals.Contains(x))
                    .Distinct().ToArray();
                if (newSignals.Length > 0) LoadValues(stream, newSignals, cancellationToken);
            }, cancellationToken);
        }
        catch (Exception e) when (IsDataException(e))
        {
            throw new InvalidDataException("The FST file is damaged or incomplete", e);
        }
        finally
        {
            _loadLock.Release();
        }
    }

    public static bool IsFst(ReadOnlySpan<byte> header)
    {
        if (header.Length < 9) return false;
        return (BlockType)header[0] switch
        {
            BlockType.Header => BinaryPrimitives.ReadUInt64BigEndian(header[1..]) == HeaderLength,
            BlockType.CompressedFile => true,
            _ => false
        };
    }

    private static bool IsDataException(Exception e)
    {
        return e is IndexOutOfRangeException or ArgumentException or OverflowException or EndOfStreamException;
    }

    private Stream OpenFile()
    {
        if (_unpackedFile != null) return new MemoryStream(_unpackedFile, false);

        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.ReadByte() != (int)BlockType.CompressedFile)
        {
            stream.Position = 0;
            return stream;
        }

        using (stream)
        {
            var length = ReadUInt64(stream);
            var size = ReadUInt64(stream);
            _unpackedFile = FstCompression.DecompressGzip(ReadBytes(stream, checked((long)length - 16)), size);
        }

        return new MemoryStream(_unpackedFile, false);
    }

    private VcdFile ReadBlocks(Stream stream)
    {
        var definition = new VcdDefinition();
        byte[]? hierarchy = null;
        var hasHeader = false;

        while (stream.Position < stream.Length)
        {
            var type = (BlockType)stream.ReadByte();
            var start = stream.Position;
            var length = checked((long)ReadUInt64(stream));

            // The length is written at last, so it is 0 for a file that is not finished
            if (length < 8 || start + length > stream.Length) break;

            switch (type)
            {
                case BlockType.Header:
                    ReadHeader(ReadBytes(stream, length - 8), definition);
                    hasHeader = true;
                    break;
                case BlockType.Geometry:
                    ReadGeometry(stream, length);
                    break;
                case BlockType.Hierarchy:
                {
                    var size = ReadUInt64(stream);
                    hierarchy = FstCompression.DecompressGzip(ReadBytes(stream, length - 16), size);
                    break;
                }
                case BlockType.HierarchyLz4:
                {
                    var size = ReadUInt64(stream);
                    hierarchy = FstCompression.DecompressLz4(ReadBytes(stream, length - 16), size);
                    break;
                }
                case BlockType.HierarchyLz4Twice:
                {
                    var size = ReadUInt64(stream);
                    var reader = new FstDataReader(ReadBytes(stream, length - 16));
                    var innerSize = reader.ReadVarUInt();
                    var inner = FstCompression.DecompressLz4(reader.ReadToEnd(), innerSize);
                    hierarchy = FstCompression.DecompressLz4(inner, size);
                    break;
                }
                case BlockType.Values or BlockType.ValuesDynamicAlias or BlockType.ValuesDynamicAlias2:
                    _valueBlocks.Add(new ValueBlock(type, start, length));
                    break;
            }

            stream.Position = start + length;
        }

        if (!hasHeader || hierarchy == null || _lengths.Length == 0 && _valueBlocks.Count > 0)
            throw new InvalidDataException(
                "The FST file is incomplete. The simulator has to close the file before it can be opened.");

        ReadHierarchy(hierarchy, definition);
        return new VcdFile(definition);
    }

    private void ReadHeader(ReadOnlySpan<byte> data, VcdDefinition definition)
    {
        _endTime = BinaryPrimitives.ReadInt64BigEndian(data[8..]);

        // The writer stores e in its own byte order
        _swapDoubles = Math.Abs(BinaryPrimitives.ReadDoubleLittleEndian(data[16..]) - Math.E) > 1e-6;

        // Exponent of the time unit in seconds. The definition uses femtoseconds.
        var exponent = (sbyte)data[64] + 15;
        definition.TimeScale = 1;
        for (var i = 0; i < Math.Min(exponent, 18); i++) definition.TimeScale *= 10;
    }

    private void ReadGeometry(Stream stream, long length)
    {
        var size = ReadUInt64(stream);
        var count = checked((int)ReadUInt64(stream));
        var data = ReadBytes(stream, length - 24);
        if ((ulong)data.Length != size) data = FstCompression.DecompressZlib(data, size);
        if (count > data.Length) throw new InvalidDataException("Invalid number of signals in FST file");

        _lengths = new int[count];
        _isReal = new bool[count];
        var reader = new FstDataReader(data);
        for (var i = 0; i < count; i++)
        {
            var value = reader.ReadVarUInt();
            _isReal[i] = value == 0;
            _lengths[i] = value switch
            {
                0 => sizeof(double),
                uint.MaxValue => VariableLength,
                _ => checked((int)value)
            };
        }
    }

    private void ReadHierarchy(ReadOnlySpan<byte> data, VcdDefinition definition)
    {
        const byte attributeBegin = 252;
        const byte attributeEnd = 253;
        const byte scopeBegin = 254;
        const byte scopeEnd = 255;

        IScopeHolder scope = definition;
        var reader = new FstDataReader(data);
        var lastHandle = 0;

        while (!reader.IsAtEnd)
        {
            var tag = reader.ReadByte();
            switch (tag)
            {
                case scopeBegin:
                {
                    reader.ReadByte(); // Type of the scope
                    var name = reader.ReadString();
                    reader.ReadString(); // Name of the component
                    var newScope = new VcdScope(scope, name);
                    scope.Scopes.Add(newScope);
                    scope = newScope;
                    break;
                }
                case scopeEnd:
                    scope = scope.Parent ?? scope;
                    break;
                case attributeBegin:
                    reader.ReadByte();
                    reader.ReadByte();
                    reader.ReadString();
                    reader.ReadVarUInt();
                    break;
                case attributeEnd:
                    break;
                default:
                {
                    reader.ReadByte(); // Direction
                    var name = GetSignalName(reader.ReadString());
                    reader.ReadVarUInt(); // Same as the length in the geometry block
                    var alias = reader.ReadVarInt32();
                    var handle = alias == 0 ? ++lastHandle : alias;
                    scope.Signals.Add(GetSignal(definition, handle, name, tag));
                    break;
                }
            }
        }
    }

    /// <summary>
    ///     Removes the range that is separated with a space, like it is done for VCD files.
    /// </summary>
    private static string GetSignalName(string name)
    {
        var space = name.IndexOf(' ');
        return space > 0 ? name[..space] : name;
    }

    private IVcdSignal GetSignal(VcdDefinition definition, int handle, string name, byte variableType)
    {
        var id = handle.ToString();
        if (definition.SignalRegister.TryGetValue(id, out var signal))
        {
            if (signal.Name == name) return signal;

            // The same values with another name, for example a port. This is cheap as values are loaded on demand.
            id = $"{id}:{name}";
            if (definition.SignalRegister.TryGetValue(id, out signal)) return signal;
        }

        var length = _lengths[handle - 1];
        var type = _isReal[handle - 1] ? VcdLineType.Real
            : length == VariableLength ? VcdLineType.String
            : variableType switch
            {
                0 => VcdLineType.Event,
                1 or 8 or 24 or 25 or 26 or 27 => VcdLineType.Integer, // integer, time, int, shortint, longint, byte
                2 => VcdLineType.Parameter,
                5 => VcdLineType.Reg,
                _ => VcdLineType.Wire
            };

        signal = VcdParser.CreateSignal(definition, type, type == VcdLineType.Real ? 64 : Math.Max(1, length), id, name);
        definition.SignalRegister.Add(id, signal);
        _signalHandles.Add(signal, handle - 1);
        return signal;
    }

    private void LoadTimes(Stream stream)
    {
        if (_timesLoaded) return;

        var times = new List<long>();
        foreach (var block in _valueBlocks)
        {
            // The block ends with: times, size of times, compressed size of times, number of times
            var end = block.Start + block.Length;
            stream.Position = end - 24;
            var size = ReadUInt64(stream);
            var compressedSize = checked((long)ReadUInt64(stream));
            var count = checked((int)ReadUInt64(stream));

            stream.Position = end - 24 - compressedSize;
            var data = ReadBytes(stream, compressedSize);
            if ((ulong)data.Length != size) data = FstCompression.DecompressZlib(data, size);
            if (count > data.Length) throw new InvalidDataException("Invalid number of times in FST file");

            stream.Position = block.Start + 8;
            var beginTime = checked((long)ReadUInt64(stream));

            var reader = new FstDataReader(data);
            var time = 0L;
            block.FirstTimeIndex = times.Count;
            block.TimeCount = count;
            for (var i = 0; i < count; i++)
            {
                time += checked((long)reader.ReadVarUInt());

                // The initial values can be older than the first change
                if (times.Count == 0 && beginTime < time)
                {
                    times.Add(beginTime);
                    block.FirstTimeIndex++;
                }

                times.Add(time);
            }

            if (times.Count == 0) times.Add(beginTime);

            block.ChainIndexEnd = end - 24 - compressedSize - 8;
        }

        lock (File.Definition.DataLock)
        {
            File.Definition.ChangeTimes.AddRange(times);
        }

        _timesLoaded = true;
    }

    private void LoadValues(Stream stream, VcdSignalBase[] signals, CancellationToken cancellationToken)
    {
        try
        {
            var buffers = signals.Select(x => x.CreateBuffer()).ToArray();
            var isFirst = true;

            foreach (var block in _valueBlocks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                LoadBlock(stream, block, signals, buffers, isFirst);
                isFirst = false;

                lock (File.Definition.DataLock)
                {
                    for (var i = 0; i < signals.Length; i++)
                    {
                        signals[i].Append(buffers[i], 0, 0);
                        buffers[i].Clear();
                    }
                }
            }

            _loadedSignals.UnionWith(signals);
        }
        catch
        {
            // Allows to load the signals again
            foreach (var signal in signals) signal.Clear();
            throw;
        }
    }

    private void LoadBlock(Stream stream, ValueBlock block, VcdSignalBase[] signals, ChangeBuffer[] buffers,
        bool readInitialValues)
    {
        // Skip length, begin time, end time and required memory
        stream.Position = block.Start + 32;
        var frameSize = ReadVarUInt(stream);
        var frameCompressedSize = checked((long)ReadVarUInt(stream));
        var frameSignals = checked((int)ReadVarUInt(stream));

        // All blocks have the values at their start, but only the ones of the first block are not known already
        if (readInitialValues)
        {
            var frame = ReadBytes(stream, frameCompressedSize);
            if ((ulong)frame.Length != frameSize) frame = FstCompression.DecompressZlib(frame, frameSize);
            ReadInitialValues(frame, frameSignals, signals, buffers);
        }
        else
        {
            stream.Position += frameCompressedSize;
        }

        var signalCount = checked((int)ReadVarUInt(stream));
        var chainStart = stream.Position;
        var packType = stream.ReadByte();
        var (positions, lengths) = ReadChainIndex(stream, block, chainStart, signalCount);

        for (var i = 0; i < signals.Length; i++)
        {
            var handle = _signalHandles[signals[i]];
            if (handle >= signalCount || positions[handle] == 0) continue;

            stream.Position = chainStart + positions[handle];
            var data = ReadBytes(stream, lengths[handle]);
            var reader = new FstDataReader(data);
            var size = reader.ReadVarUInt();
            if (size > 0)
            {
                var compressed = reader.ReadToEnd();
                data = packType switch
                {
                    '4' => FstCompression.DecompressLz4(compressed, size),
                    'F' => FstCompression.DecompressFastLz(compressed, size),
                    _ => FstCompression.DecompressZlib(compressed.ToArray(), size)
                };
                reader = new FstDataReader(data);
            }

            ReadChanges(ref reader, block, handle, buffers[i]);
        }
    }

    private void ReadInitialValues(ReadOnlySpan<byte> frame, int frameSignals, VcdSignalBase[] signals,
        ChangeBuffer[] buffers)
    {
        var offsets = new Dictionary<int, int>();
        foreach (var signal in signals) offsets.TryAdd(_signalHandles[signal], 0);

        var offset = 0;
        for (var handle = 0; handle < Math.Min(frameSignals, _lengths.Length); handle++)
        {
            if (offsets.ContainsKey(handle)) offsets[handle] = offset;
            offset += _lengths[handle];
        }

        for (var i = 0; i < signals.Length; i++)
        {
            var handle = _signalHandles[signals[i]];
            if (handle >= frameSignals || _lengths[handle] == VariableLength) continue;
            AddValue(buffers[i], 0, frame.Slice(offsets[handle], _lengths[handle]));
        }
    }

    /// <summary>
    ///     Reads where the changes of each signal are, relative to the start of the chains. The position is 0 for signals
    ///     without changes.
    /// </summary>
    private static (long[] positions, long[] lengths) ReadChainIndex(Stream stream, ValueBlock block, long chainStart,
        int signalCount)
    {
        stream.Position = block.ChainIndexEnd;
        var indexSize = checked((long)ReadUInt64(stream));
        var indexStart = block.ChainIndexEnd - indexSize;
        stream.Position = indexStart;
        var reader = new FstDataReader(ReadBytes(stream, indexSize));

        // Damaged files can not lead to a huge allocation, as each signal needs memory in the geometry block as well
        var positions = new long[signalCount];
        var lengths = new long[signalCount];
        var aliases = new int[signalCount]; // Number of the other signal + 1

        var signal = 0;
        var lastWithData = -1;
        var position = 0L;
        var lastAlias = 0;

        void AddPosition(long distance)
        {
            position += distance;
            if (lastWithData >= 0) lengths[lastWithData] = position - positions[lastWithData];
            positions[signal] = position;
            lastWithData = signal++;
        }

        while (!reader.IsAtEnd)
            if (block.Type == BlockType.ValuesDynamicAlias2)
            {
                var start = reader;
                if ((reader.ReadByte() & 1) == 0)
                {
                    reader = start;
                    signal += checked((int)(reader.ReadVarUInt() >> 1));
                    continue;
                }

                reader = start;
                var value = reader.ReadSignedVarInt() >> 1;
                if (value > 0)
                {
                    AddPosition(value);
                }
                else
                {
                    if (value < 0) lastAlias = checked((int)-value);
                    aliases[signal++] = lastAlias;
                }
            }
            else
            {
                var value = reader.ReadVarUInt();
                if (value == 0) aliases[signal++] = reader.ReadVarInt32();
                else if ((value & 1) != 0) AddPosition((long)(value >> 1));
                else signal += checked((int)(value >> 1));
            }

        if (lastWithData >= 0) lengths[lastWithData] = indexStart - chainStart - positions[lastWithData];

        for (var i = 0; i < signalCount; i++)
        {
            if (aliases[i] == 0) continue;
            positions[i] = positions[aliases[i] - 1];
            lengths[i] = lengths[aliases[i] - 1];
        }

        return (positions, lengths);
    }

    private void ReadChanges(ref FstDataReader reader, ValueBlock block, int handle, ChangeBuffer buffer)
    {
        const string specialValues = "xzhuwl-?";

        var length = _lengths[handle];
        var timeIndex = 0;
        Span<byte> singleValue = stackalloc byte[1];
        var unpacked = _isReal[handle] ? new byte[length] : [];

        while (!reader.IsAtEnd)
        {
            var header = reader.ReadVarUInt();
            scoped ReadOnlySpan<byte> value;
            var isPacked = false;

            if (length == 1)
            {
                if ((header & 1) == 0)
                {
                    timeIndex += checked((int)(header >> 2));
                    singleValue[0] = (byte)('0' + ((header >> 1) & 1));
                }
                else
                {
                    timeIndex += checked((int)(header >> 4));
                    singleValue[0] = (byte)specialValues[(int)((header >> 1) & 7)];
                }

                value = singleValue;
            }
            else
            {
                timeIndex += checked((int)(header >> 1));
                if (length == VariableLength)
                {
                    value = reader.ReadBytes(reader.ReadVarInt32());
                }
                else
                {
                    isPacked = (header & 1) == 0;
                    value = reader.ReadBytes(isPacked ? (length + 7) / 8 : length);
                }
            }

            if (timeIndex >= block.TimeCount) throw new InvalidDataException("Invalid time in FST file");
            var globalTimeIndex = block.FirstTimeIndex + timeIndex;

            // An initial value is replaced if the signal changes at the same time
            if (buffer.Count == 1 && globalTimeIndex == 0 && length != VariableLength) buffer.RemoveLast();

            if (isPacked && buffer.Kind == ChangeKind.Vector)
            {
                LogicPacking.PackBits(value, length, buffer.Add(globalTimeIndex));
                buffer.DropLastIfUnchanged();
            }
            else if (isPacked)
            {
                // The bytes of the number are all '0' or '1' by accident
                for (var i = 0; i < length; i++)
                    unpacked[i] = (byte)('0' + ((value[i >> 3] >> (7 - (i & 7))) & 1));
                AddValue(buffer, globalTimeIndex, unpacked);
            }
            else
            {
                AddValue(buffer, globalTimeIndex, value);
            }
        }
    }

    private void AddValue(ChangeBuffer buffer, int timeIndex, ReadOnlySpan<byte> value)
    {
        switch (buffer.Kind)
        {
            case ChangeKind.Logic:
                LogicPacking.PackChars(value, 1, buffer.Add(timeIndex));
                break;
            case ChangeKind.Vector:
                LogicPacking.PackChars(value, buffer.BitWidth, buffer.Add(timeIndex));
                buffer.DropLastIfUnchanged();
                break;
            case ChangeKind.Double:
                var target = buffer.Add(timeIndex);
                value.CopyTo(target);
                if (_swapDoubles) target.Reverse();
                break;
            case ChangeKind.Text:
                buffer.AddText(timeIndex, Encoding.UTF8.GetString(value));
                break;
        }
    }

    private static byte[] ReadBytes(Stream stream, long length)
    {
        if (length < 0 || length > stream.Length - stream.Position) throw new EndOfStreamException();
        var data = new byte[length];
        stream.ReadExactly(data);
        return data;
    }

    private static ulong ReadUInt64(Stream stream)
    {
        Span<byte> data = stackalloc byte[8];
        stream.ReadExactly(data);
        return BinaryPrimitives.ReadUInt64BigEndian(data);
    }

    private static ulong ReadVarUInt(Stream stream)
    {
        ulong result = 0;
        var shift = 0;
        int next;
        do
        {
            next = stream.ReadByte();
            if (next < 0) throw new EndOfStreamException();
            result |= (ulong)(next & 0x7F) << shift;
            shift += 7;
        } while ((next & 0x80) != 0);

        return result;
    }

    private enum BlockType : byte
    {
        Header = 0,
        Values = 1,
        Geometry = 3,
        Hierarchy = 4,
        ValuesDynamicAlias = 5,
        HierarchyLz4 = 6,
        HierarchyLz4Twice = 7,
        ValuesDynamicAlias2 = 8,
        CompressedFile = 254
    }

    /// <param name="Type">Defines how the chain index is stored</param>
    /// <param name="Start">Position after the block type</param>
    /// <param name="Length">Length from the start position</param>
    private sealed record ValueBlock(BlockType Type, long Start, long Length)
    {
        public int FirstTimeIndex { get; set; }
        public int TimeCount { get; set; }

        /// <summary>
        ///     Position behind the chain index, where its size is stored.
        /// </summary>
        public long ChainIndexEnd { get; set; }
    }
}
