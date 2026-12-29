using System.Runtime.InteropServices;
using System.Text;
using OneWare.Vcd.Parser.Changes;
using OneWare.Vcd.Parser.Data;

namespace OneWare.Vcd.Parser.Ghw;

/// <summary>
///     Reads GHW files from GHDL. They contain all VHDL types, including enumerations, records and arrays.
/// </summary>
internal sealed class GhwReader(string path) : IWaveformReader
{
    private const int CommitBytes = 4 * 1024 * 1024;

    private readonly List<Output> _outputs = [];

    private long _dataPosition;
    private GhwScalar?[] _elementTypes = [];
    private VcdFile? _file;
    private bool _isBigEndian;

    /// <summary>
    ///     The signals that contain an element, by number of the element.
    /// </summary>
    private List<Output>?[] _outputsByElement = [];

    private string[] _strings = [];
    private GhwType[] _types = [];

    public bool SupportsLive => false;

    public static bool IsGhw(ReadOnlySpan<byte> header)
    {
        return header.StartsWith("GHDLwave\n"u8);
    }

    public VcdFile ReadDefinition()
    {
        try
        {
            using var stream = OpenFile();
            var header = new byte[16];
            stream.ReadBytes(header);
            if (!IsGhw(header)) throw new InvalidDataException("This is not a GHW file");
            _isBigEndian = stream.IsBigEndian = header[12] == 2;

            // GHW files always use femtoseconds
            var definition = new VcdDefinition { TimeScale = 1 };

            while (true)
                switch (stream.ReadTag())
                {
                    case "STR":
                        ReadStrings(stream);
                        break;
                    case "TYP":
                        ReadTypes(stream);
                        break;
                    case "WKT":
                        ReadWellKnownTypes(stream);
                        break;
                    case "HIE":
                        ReadHierarchy(stream, definition);
                        break;
                    case "EOH":
                        _dataPosition = stream.Position;
                        return _file = new VcdFile(definition);
                    case { } tag:
                        throw new InvalidDataException($"Unknown section {tag} in GHW file");
                    case null:
                        throw new EndOfStreamException();
                }
        }
        catch (Exception e) when (IsDataException(e))
        {
            throw new InvalidDataException("The GHW file is damaged or incomplete", e);
        }
    }

    public Task<long?> FindLastTimeAsync()
    {
        return Task.FromResult<long?>(null);
    }

    public Task ReadSignalsAsync(IProgress<int>? progress, int threads, bool live, CancellationToken cancellationToken)
    {
        var file = _file ?? throw new InvalidOperationException("The definition is not loaded");
        return Task.Run(() =>
        {
            ReadValues(file.Definition, progress, cancellationToken);
            progress?.Report(100);
        }, cancellationToken);
    }

    public Task LoadSignalsAsync(IReadOnlyCollection<IVcdSignal> signals, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    private static bool IsDataException(Exception e)
    {
        return e is IndexOutOfRangeException or ArgumentException or OverflowException or EndOfStreamException
            or InvalidCastException;
    }

    private GhwStream OpenFile()
    {
        return new GhwStream(new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 1)) { IsBigEndian = _isBigEndian };
    }

    #region Strings and types

    private void ReadStrings(GhwStream stream)
    {
        stream.ReadInt32();
        var count = ReadCount(stream);
        stream.ReadInt32(); // Size of all strings

        var strings = new List<string> { "<anonymous>" };
        var current = new List<byte>();
        var sharedLength = 0;

        for (var i = 0; i < count; i++)
        {
            // Each string starts with a part of the previous one
            current.RemoveRange(sharedLength, current.Count - sharedLength);

            byte next;
            while ((next = stream.ReadByte()) is not (<= 31 or >= 128 and <= 159)) current.Add(next);
            strings.Add(Encoding.Latin1.GetString(CollectionsMarshal.AsSpan(current)));

            sharedLength = next & 0x1F;
            for (var shift = 5; next >= 128; shift += 5)
            {
                next = stream.ReadByte();
                sharedLength |= (next & 0x1F) << shift;
            }
        }

        stream.ExpectTag("EOS");
        _strings = strings.ToArray();
    }

    private string ReadString(GhwStream stream)
    {
        return _strings[stream.ReadUnsigned()];
    }

    private static int ReadCount(GhwStream stream)
    {
        var count = stream.ReadInt32();
        // Each entry has at least one byte
        if (count < 0 || count > stream.Length) throw new InvalidDataException("Invalid count in GHW file");
        return count;
    }

    private static int ReadSmallCount(GhwStream stream)
    {
        var count = stream.ReadUnsigned();
        if (count > stream.Length) throw new InvalidDataException("Invalid count in GHW file");
        return count;
    }

    private GhwType ReadTypeReference(GhwStream stream)
    {
        return _types[stream.ReadUnsigned() - 1];
    }

    private void ReadTypes(GhwStream stream)
    {
        stream.ReadInt32();
        _types = new GhwType[ReadCount(stream)];
        for (var i = 0; i < _types.Length; i++) _types[i] = ReadType(stream);
        if (stream.ReadByte() != 0) throw new InvalidDataException("Invalid end of the types in GHW file");
    }

    private GhwType ReadType(GhwStream stream)
    {
        var kind = (TypeKind)stream.ReadByte();
        var name = ReadString(stream);

        switch (kind)
        {
            case TypeKind.B2 or TypeKind.E8:
            {
                var literals = new string[ReadSmallCount(stream)];
                for (var i = 0; i < literals.Length; i++) literals[i] = ReadString(stream);
                return new GhwScalar(kind == TypeKind.B2 ? GhwScalarKind.B2 : GhwScalarKind.E8, literals);
            }
            case TypeKind.I32:
                return new GhwScalar(GhwScalarKind.I32, []);
            case TypeKind.I64:
                return new GhwScalar(GhwScalarKind.I64, []);
            case TypeKind.F64:
                return new GhwScalar(GhwScalarKind.F64, []);
            case TypeKind.P32 or TypeKind.P64:
            {
                var units = new VcdUnit[ReadSmallCount(stream)];
                for (var i = 0; i < units.Length; i++) units[i] = new VcdUnit(ReadString(stream), stream.ReadSigned());

                return new GhwScalar(kind == TypeKind.P32 ? GhwScalarKind.I32 : GhwScalarKind.I64, [])
                {
                    Units = units.Where(x => x.Factor > 0).OrderBy(x => x.Factor).ToArray()
                };
            }
            case TypeKind.Array:
            {
                var element = ReadTypeReference(stream);
                var dimensions = new GhwType[ReadSmallCount(stream)];
                for (var i = 0; i < dimensions.Length; i++) dimensions[i] = ReadTypeReference(stream);
                return new GhwArray(element, dimensions);
            }
            case TypeKind.Record:
            {
                var fields = new (string, GhwType)[ReadSmallCount(stream)];
                for (var i = 0; i < fields.Length; i++) fields[i] = (ReadString(stream), ReadTypeReference(stream));
                return new GhwRecord(fields);
            }
            case TypeKind.SubtypeScalar:
            {
                var type = ReadTypeReference(stream);
                ReadRange(stream);
                return type;
            }
            case TypeKind.SubtypeArray or TypeKind.SubtypeRecord:
                return ReadBounds(stream, ReadTypeReference(stream));
            case TypeKind.SubtypeUnboundedArray or TypeKind.SubtypeUnboundedRecord:
                return ReadTypeReference(stream);
            default:
                throw new InvalidDataException($"Unknown type {kind} ({name}) in GHW file");
        }
    }

    /// <summary>
    ///     Reads the bounds that are missing in <paramref name="type" />.
    /// </summary>
    private static GhwType ReadBounds(GhwStream stream, GhwType type)
    {
        switch (type)
        {
            case GhwArray array:
            {
                var ranges = new GhwRange[array.Dimensions.Length];
                for (var i = 0; i < ranges.Length; i++) ranges[i] = ReadRange(stream);
                var element = IsUnbounded(array.Element) ? ReadBounds(stream, array.Element) : array.Element;
                return new GhwArraySubtype(array, element, ranges);
            }
            case GhwArraySubtype subtype:
                // A subtype can constrain a base type that has bounds already
                return ReadBounds(stream, subtype.Base);
            case GhwRecord record:
                return new GhwRecord(record.Fields
                    .Select(x => (x.Name, IsUnbounded(x.Type) ? ReadBounds(stream, x.Type) : x.Type)).ToArray());
            default:
                throw new InvalidDataException("Invalid subtype in GHW file");
        }
    }

    private static bool IsUnbounded(GhwType type)
    {
        return type switch
        {
            GhwArray => true,
            GhwRecord record => record.Fields.Any(x => IsUnbounded(x.Type)),
            _ => false
        };
    }

    private static GhwRange ReadRange(GhwStream stream)
    {
        var header = stream.ReadByte();
        var isDownto = (header & 0x80) != 0;
        switch ((TypeKind)(header & 0x7F))
        {
            case TypeKind.B2 or TypeKind.E8:
                return new GhwRange(isDownto, stream.ReadByte(), stream.ReadByte());
            case TypeKind.I32 or TypeKind.I64 or TypeKind.P32 or TypeKind.P64:
                return new GhwRange(isDownto, stream.ReadSigned(), stream.ReadSigned());
            case TypeKind.F64:
                // Not needed, as arrays never use this
                stream.ReadInt64();
                stream.ReadInt64();
                return default;
            default:
                throw new InvalidDataException("Invalid range in GHW file");
        }
    }

    private void ReadWellKnownTypes(GhwStream stream)
    {
        const byte stdUlogic = 3;

        stream.ReadInt32();
        while (stream.ReadByte() is var kind and not 0)
        {
            var type = ReadTypeReference(stream);
            if (kind == stdUlogic && type is GhwScalar scalar) scalar.IsStdLogic = true;
        }
    }

    #endregion

    #region Hierarchy

    private void ReadHierarchy(GhwStream stream, VcdDefinition definition)
    {
        stream.ReadInt32();
        ReadCount(stream); // Scopes
        ReadCount(stream); // Declared signals
        var elementCount = ReadCount(stream);
        _elementTypes = new GhwScalar?[elementCount + 1];
        _outputsByElement = new List<Output>?[elementCount + 1];

        IScopeHolder scope = definition;

        while (true)
        {
            var kind = (HierarchyKind)stream.ReadByte();
            switch (kind)
            {
                case HierarchyKind.End:
                    return;
                case HierarchyKind.EndOfScope:
                    scope = scope.Parent ?? throw new InvalidDataException("Invalid scopes in GHW file");
                    continue;
            }

            var name = ReadString(stream);

            switch (kind)
            {
                case HierarchyKind.Process:
                    // Has no content and no end
                    break;
                case HierarchyKind.Block or HierarchyKind.GenerateIf or HierarchyKind.GenerateFor
                    or HierarchyKind.Instance or HierarchyKind.Package:
                    if (kind == HierarchyKind.GenerateFor)
                    {
                        var type = (GhwScalar)ReadTypeReference(stream);
                        name += $"({FormatLiteral(type, ReadValue(stream, type))})";
                    }

                    var newScope = new VcdScope(scope, name);
                    scope.Scopes.Add(newScope);
                    scope = newScope;
                    break;
                case HierarchyKind.Generic or >= HierarchyKind.Signal and <= HierarchyKind.PortLinkage:
                    AddSignal(stream, definition, scope, name, ReadTypeReference(stream));
                    break;
                default:
                    throw new InvalidDataException($"Unknown declaration {kind} in GHW file");
            }
        }
    }

    /// <summary>
    ///     Adds the signal to the scope. Records and arrays are added as signal, and as scope with their elements. Returns
    ///     <see langword="null" /> if the signal has no elements.
    /// </summary>
    private IVcdSignal? AddSignal(GhwStream stream, VcdDefinition definition, IScopeHolder scope, string name,
        GhwType type)
    {
        switch (type)
        {
            case GhwScalar scalar:
                return AddOutput(definition, scope, name, scalar, [ReadElement(stream, scalar)]);
            case GhwArraySubtype { Element: GhwScalar { IsLogic: true } element, Ranges: [var range] }:
            {
                if (range.Length > _elementTypes.Length)
                    throw new InvalidDataException("Invalid array size in GHW file");

                var elements = new int[range.Length];
                for (var i = 0; i < elements.Length; i++) elements[i] = ReadElement(stream, element);
                return elements.Length > 0
                    ? AddOutput(definition, scope, $"{name}[{range.Left}:{range.Right}]", element, elements)
                    : null;
            }
            case GhwArraySubtype array:
            {
                var newScope = new VcdScope(scope, name);
                scope.Scopes.Add(newScope);
                var elements = new List<VcdCompositeElement>();
                AddArrayElements(stream, definition, newScope, name, array, 0, "", elements);
                var rowLength = array.Ranges.Length > 1 ? (int)array.Ranges[^1].Length : 0;
                return AddComposite(definition, scope, newScope, true, rowLength, elements);
            }
            case GhwRecord record:
            {
                var newScope = new VcdScope(scope, name);
                scope.Scopes.Add(newScope);
                var elements = new List<VcdCompositeElement>();
                foreach (var (fieldName, fieldType) in record.Fields)
                    if (AddSignal(stream, definition, newScope, $"{name}.{fieldName}", fieldType) is { } field)
                        elements.Add(new VcdCompositeElement(field.Name[(name.Length + 1)..], field));
                return AddComposite(definition, scope, newScope, false, 0, elements);
            }
            default:
                throw new InvalidDataException($"Signal {name} has no bounds in GHW file");
        }
    }

    private static VcdCompositeSignal? AddComposite(VcdDefinition definition, IScopeHolder scope, VcdScope elementScope,
        bool isArray, int rowLength, IReadOnlyList<VcdCompositeElement> elements)
    {
        if (elements.Count == 0) return null;

        // The path does not change when the simulation is started again, unlike the numbers of the elements
        var id = elementScope.Name;
        for (var parent = scope; parent is VcdScope parentScope; parent = parentScope.Parent)
            id = $"{parentScope.Name}/{id}";
        while (definition.SignalRegister.ContainsKey(id)) id += "'";

        var signal = new VcdCompositeSignal(definition, id, elementScope.Name, isArray, rowLength, elements);
        definition.SignalRegister.Add(id, signal);
        scope.Signals.Add(signal);
        return signal;
    }

    private void AddArrayElements(GhwStream stream, VcdDefinition definition, IScopeHolder scope, string name,
        GhwArraySubtype array, int dimension, string indices, List<VcdCompositeElement> elements)
    {
        var range = array.Ranges[dimension];
        for (var i = 0L; i < range.Length; i++)
        {
            var index = range.GetIndex(i);
            var text = array.Base.Dimensions[dimension] is GhwScalar { Literals.Length: > 0 } type
                ? FormatLiteral(type, index)
                : index.ToString();
            var allIndices = dimension == 0 ? text : $"{indices},{text}";

            if (dimension + 1 < array.Ranges.Length)
                AddArrayElements(stream, definition, scope, name, array, dimension + 1, allIndices, elements);
            else if (AddSignal(stream, definition, scope, $"{name}({allIndices})", array.Element) is { } element)
                elements.Add(new VcdCompositeElement($"({allIndices})", element));
        }
    }

    private int ReadElement(GhwStream stream, GhwScalar type)
    {
        var element = stream.ReadUnsigned();
        if (element == 0) throw new InvalidDataException("Invalid signal number in GHW file");
        _elementTypes[element] = type;
        return element;
    }

    private IVcdSignal AddOutput(VcdDefinition definition, IScopeHolder scope, string name, GhwScalar type, int[] elements)
    {
        var id = GetId(elements);
        if (definition.SignalRegister.TryGetValue(id, out var existing))
        {
            if (existing.Name != name)
            {
                // The same signal with another name, for example a port
                id = $"{id}:{name}";
                definition.SignalRegister.TryGetValue(id, out existing);
            }

            if (existing != null)
            {
                scope.Signals.Add(existing);
                return existing;
            }
        }

        var (lineType, bitWidth) = type switch
        {
            { IsLogic: true } => (VcdLineType.Reg, elements.Length),
            { Kind: GhwScalarKind.I32 } => (VcdLineType.Integer, 32),
            { Kind: GhwScalarKind.I64 } => (VcdLineType.Integer, 64),
            { Kind: GhwScalarKind.F64 } => (VcdLineType.Real, 64),
            _ => (VcdLineType.String, 1)
        };

        var signal = VcdParser.CreateSignal(definition, lineType, bitWidth, id, name, type.Units);
        definition.SignalRegister.Add(id, signal);
        scope.Signals.Add(signal);

        var output = new Output(signal, _outputs.Count, type, elements);
        _outputs.Add(output);
        foreach (var element in elements) (_outputsByElement[element] ??= []).Add(output);
        return signal;
    }

    private static string GetId(int[] elements)
    {
        for (var i = 1; i < elements.Length; i++)
            if (elements[i] != elements[0] + i)
                return string.Join(',', elements);

        return elements.Length == 1 ? $"{elements[0]}" : $"{elements[0]}-{elements[^1]}";
    }

    private static string FormatLiteral(GhwScalar type, long value)
    {
        return value >= 0 && value < type.Literals.Length ? type.Literals[value] : value.ToString();
    }

    #endregion

    #region Values

    private static long ReadValue(GhwStream stream, GhwScalar type)
    {
        return type.Kind switch
        {
            GhwScalarKind.B2 or GhwScalarKind.E8 => stream.ReadByte(),
            GhwScalarKind.F64 => stream.ReadInt64(),
            _ => stream.ReadSigned()
        };
    }

    private void ReadValues(VcdDefinition definition, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        using var stream = OpenFile();
        stream.Seek(_dataPosition);

        // The changes are stored as distance between elements that are part of a signal
        var usedElements = Enumerable.Range(0, _elementTypes.Length).Where(x => _elementTypes[x] != null).ToArray();
        var values = new long[_elementTypes.Length];
        var batch = new ChangeBatch(_outputs.Select(x => x.Signal).ToArray());
        var changed = new List<Output>();
        var lastCommit = stream.Position;

        void FinishTime(long time)
        {
            batch.SetTime(time);
            foreach (var output in changed)
            {
                output.IsChanged = false;
                AddChange(batch, output, values);
            }

            changed.Clear();

            if (stream.Position - lastCommit < CommitBytes) return;
            cancellationToken.ThrowIfCancellationRequested();
            batch.Commit(definition);
            lastCommit = stream.Position;
            progress?.Report((int)(lastCommit * 100 / Math.Max(1, stream.Length)));
        }

        void ReadElementValue(int element)
        {
            values[element] = ReadValue(stream, _elementTypes[element]!);
            foreach (var output in _outputsByElement[element]!)
            {
                if (output.IsChanged) continue;
                output.IsChanged = true;
                changed.Add(output);
            }
        }

        try
        {
            while (true)
                switch (stream.ReadTag())
                {
                    case "SNP":
                    {
                        stream.ReadInt32();
                        var time = stream.ReadInt64();
                        foreach (var element in usedElements) ReadElementValue(element);
                        stream.ExpectTag("ESN");
                        FinishTime(time);
                        break;
                    }
                    case "CYC":
                    {
                        var time = stream.ReadInt64();
                        while (true)
                        {
                            var position = -1;
                            while (stream.ReadUnsigned() is var distance and > 0)
                            {
                                position = checked(position + distance);
                                ReadElementValue(usedElements[position]);
                            }

                            FinishTime(time);

                            var timeDistance = stream.ReadSigned();
                            if (timeDistance < 0) break;
                            time = checked(time + timeDistance);
                        }

                        stream.ExpectTag("ECY");
                        break;
                    }
                    case "DIR" or "TAI":
                        return;
                    case null:
                        throw new EndOfStreamException();
                    case { } tag:
                        throw new InvalidDataException($"Unknown section {tag} in GHW file");
                }
        }
        catch (Exception e) when (IsDataException(e))
        {
            throw new InvalidDataException("The GHW file is damaged or incomplete", e);
        }
        finally
        {
            // Also shows the values before a damaged part, for example if the simulation was stopped
            if (!cancellationToken.IsCancellationRequested) batch.Commit(definition);
        }
    }

    private static void AddChange(ChangeBatch batch, Output output, long[] values)
    {
        var buffer = batch.GetBuffer(output.Index);
        var time = batch.TimeIndex;
        var type = output.Type;
        var elements = output.Elements;

        switch (buffer.Kind)
        {
            case ChangeKind.Logic:
                buffer.Add(time)[0] = (byte)ToLogic(type, values[elements[0]]);
                break;
            case ChangeKind.Vector when type.IsLogic:
                var logic = output.LogicValues;
                for (var i = 0; i < elements.Length; i++) logic[i] = ToLogic(type, values[elements[i]]);
                LogicPacking.PackLogic(logic, buffer.Add(time));
                buffer.DropLastIfUnchanged();
                break;
            case ChangeKind.Vector:
                LogicPacking.PackInteger(values[elements[0]], buffer.BitWidth, buffer.Add(time));
                buffer.DropLastIfUnchanged();
                break;
            case ChangeKind.Double:
                MemoryMarshal.Write(buffer.Add(time), BitConverter.Int64BitsToDouble(values[elements[0]]));
                break;
            case ChangeKind.Text:
                buffer.AddText(time, FormatLiteral(type, values[elements[0]]));
                break;
        }
    }

    private static StdLogic ToLogic(GhwScalar type, long value)
    {
        if (type.Kind == GhwScalarKind.B2) return value == 0 ? StdLogic.Zero : StdLogic.Full;

        // Both enumerations have the same order
        return value <= (long)StdLogic.DontCare ? (StdLogic)value : StdLogic.X;
    }

    #endregion

    private enum TypeKind : byte
    {
        B2 = 22,
        E8 = 23,
        I32 = 25,
        I64 = 26,
        F64 = 27,
        P32 = 28,
        P64 = 29,
        Array = 31,
        Record = 32,
        SubtypeScalar = 34,
        SubtypeArray = 35,
        SubtypeUnboundedArray = 37,
        SubtypeRecord = 38,
        SubtypeUnboundedRecord = 39
    }

    private enum HierarchyKind : byte
    {
        End = 0,
        Block = 3,
        GenerateIf = 4,
        GenerateFor = 5,
        Instance = 6,
        Package = 7,
        Process = 13,
        Generic = 14,
        EndOfScope = 15,
        Signal = 16,
        PortLinkage = 21
    }

    /// <summary>
    ///     A signal of the viewer and the elements of the file it consists of.
    /// </summary>
    private sealed class Output(VcdSignalBase signal, int index, GhwScalar type, int[] elements)
    {
        public VcdSignalBase Signal { get; } = signal;
        public int Index { get; } = index;
        public GhwScalar Type { get; } = type;
        public int[] Elements { get; } = elements;
        public StdLogic[] LogicValues { get; } = type.IsLogic ? new StdLogic[elements.Length] : [];
        public bool IsChanged { get; set; }
    }
}
