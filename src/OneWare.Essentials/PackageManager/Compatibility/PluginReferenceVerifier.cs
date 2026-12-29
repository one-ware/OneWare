using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace OneWare.Essentials.PackageManager.Compatibility;

/// <summary>
///     An API a plugin was compiled against that does not exist in the running application.
/// </summary>
/// <param name="PluginAssembly">Assembly of the plugin that uses the API.</param>
/// <param name="HostAssembly">Assembly that is expected to provide the API.</param>
/// <param name="Api">Type or member, for example <c>Avalonia.Controls.TextBox.set_Watermark(System.String)</c>.</param>
/// <param name="IsOwnCode">
///     <c>true</c> if the assembly uses the OneWare API itself, <c>false</c> for third-party libraries the plugin ships.
/// </param>
public sealed record MissingApi(string PluginAssembly, string HostAssembly, string Api, bool IsOwnCode);

/// <summary>
///     Verifies that every type and member a plugin references in host assemblies really exists.
/// </summary>
/// <remarks>
///     Version numbers only tell what a plugin was built against. This check reads the metadata of the plugin and
///     finds removed or changed APIs (for example of Avalonia) before they surface as a
///     <see cref="MissingMethodException" /> while the plugin is running. No plugin code is loaded or executed.
///     Members added to an interface that a plugin implements are not detected.
/// </remarks>
public static class PluginReferenceVerifier
{
    private const string OneWarePrefix = "OneWare.";

    /// <summary>
    ///     Returns the missing APIs of all <paramref name="assemblyFiles" />.
    ///     References between the files themselves, to .NET and to assemblies that can not be found are ignored.
    /// </summary>
    public static IReadOnlyList<MissingApi> FindMissingApis(IEnumerable<string> assemblyFiles)
    {
        var files = assemblyFiles.ToList();
        var shipped = files.Select(Path.GetFileNameWithoutExtension).OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var host = new HostMetadata();
        var missing = new List<MissingApi>();

        foreach (var file in files)
            try
            {
                using var stream = File.OpenRead(file);
                using var pe = new PEReader(stream);
                if (pe.HasMetadata) Verify(pe.GetMetadataReader(), shipped, host, missing);
            }
            catch (Exception e) when (e is BadImageFormatException or IOException or UnauthorizedAccessException)
            {
                // Not a readable managed assembly, loading it reports the actual problem
            }

        return missing;
    }

    private static void Verify(MetadataReader plugin, HashSet<string> shipped, HostMetadata host,
        List<MissingApi> missing)
    {
        if (!plugin.IsAssembly) return;

        var pluginName = plugin.GetString(plugin.GetAssemblyDefinition().Name);
        var isOwnCode = plugin.AssemblyReferences.Any(x =>
            plugin.GetString(plugin.GetAssemblyReference(x).Name)
                .StartsWith(OneWarePrefix, StringComparison.OrdinalIgnoreCase));

        var reported = new HashSet<string>();

        void Report(string assembly, string api)
        {
            if (reported.Add(api)) missing.Add(new MissingApi(pluginName, assembly, api, isOwnCode));
        }

        foreach (var handle in plugin.TypeReferences)
            if (ResolveHostType(plugin, handle, shipped, host) is { Type: null } unresolved)
                Report(unresolved.Assembly, unresolved.Name);

        foreach (var handle in plugin.MemberReferences)
        {
            var member = plugin.GetMemberReference(handle);
            if (GetParentType(plugin, member.Parent) is not { } parent ||
                ResolveHostType(plugin, parent, shipped, host) is not { Type: { } type } resolved) continue;

            var name = plugin.GetString(member.Name);

            if (member.GetKind() == MemberReferenceKind.Field)
            {
                var fieldType = member.DecodeFieldSignature(SignatureNames.Instance, null);
                if (!host.HasField(type, name, fieldType)) Report(resolved.Assembly, $"{resolved.Name}.{name}");
            }
            else
            {
                var signature = member.DecodeMethodSignature(SignatureNames.Instance, null);
                if (!host.HasMethod(type, name, signature))
                    Report(resolved.Assembly,
                        $"{resolved.Name}.{name}({string.Join(", ", signature.ParameterTypes)})");
            }
        }
    }

    /// <summary>
    ///     The type reference a member belongs to. Arrays and types defined by the plugin itself return <c>null</c>.
    /// </summary>
    private static TypeReferenceHandle? GetParentType(MetadataReader reader, EntityHandle parent)
    {
        if (parent.Kind == HandleKind.TypeReference) return (TypeReferenceHandle)parent;
        if (parent.Kind != HandleKind.TypeSpecification) return null;

        return GetGenericDefinition(reader, (TypeSpecificationHandle)parent) is
            { Kind: HandleKind.TypeReference } definition
            ? (TypeReferenceHandle)definition
            : null;
    }

    private static EntityHandle? GetGenericDefinition(MetadataReader reader, TypeSpecificationHandle handle)
    {
        var blob = reader.GetBlobReader(reader.GetTypeSpecification(handle).Signature);
        if (blob.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance) return null;

        blob.ReadByte(); // class or value type
        return blob.ReadTypeHandle();
    }

    /// <returns>
    ///     <c>null</c> if the type is not part of the host, a result without <see cref="HostReference.Type" /> if it is missing.
    /// </returns>
    private static HostReference? ResolveHostType(MetadataReader reader, TypeReferenceHandle handle,
        HashSet<string> shipped, HostMetadata host)
    {
        var name = SignatureNames.GetFullName(reader, handle, out var scope);
        if (scope.Kind != HandleKind.AssemblyReference) return null;

        var assembly = reader.GetString(reader.GetAssemblyReference((AssemblyReferenceHandle)scope).Name);
        if (IsFramework(assembly) || shipped.Contains(assembly) || !host.TryGetAssembly(assembly, out _)) return null;

        return host.TryFindType(assembly, name, out var type)
            ? type == null ? null : new HostReference(assembly, name, type)
            : new HostReference(assembly, name, null);
    }

    private static bool IsFramework(string assembly)
    {
        return assembly is "System" or "mscorlib" or "netstandard" or "WindowsBase" or "Microsoft.CSharp"
               || assembly.StartsWith("System.", StringComparison.Ordinal)
               || assembly.StartsWith("Microsoft.Win32.", StringComparison.Ordinal)
               || assembly.StartsWith("Microsoft.VisualBasic", StringComparison.Ordinal);
    }

    private sealed record HostReference(string Assembly, string Name, HostType? Type);

    private sealed record HostType(MetadataReader Reader, TypeDefinition Definition);

    /// <summary>
    ///     Reads the metadata of the assemblies the running application provides.
    /// </summary>
    private sealed class HostMetadata
    {
        private readonly Dictionary<string, HostAssembly?> _assemblies = new(StringComparer.OrdinalIgnoreCase);

        public bool TryGetAssembly(string name, out HostAssembly? assembly)
        {
            if (!_assemblies.TryGetValue(name, out assembly))
                _assemblies[name] = assembly = Load(name);
            return assembly != null;
        }

        /// <summary>
        ///     Finds a type and follows type forwarders. <paramref name="type" /> is <c>null</c> if it was forwarded to
        ///     an assembly that can not be inspected (for example .NET), so it can not be verified.
        /// </summary>
        public bool TryFindType(string assemblyName, string typeName, out HostType? type)
        {
            type = null;
            if (!TryGetAssembly(assemblyName, out var assembly)) return true;

            if (assembly!.Types.TryGetValue(typeName, out var handle))
            {
                type = new HostType(assembly.Reader, assembly.Reader.GetTypeDefinition(handle));
                return true;
            }

            return assembly.Forwarders.TryGetValue(typeName.Split('+')[0], out var target) &&
                   (IsFramework(target) || TryFindType(target, typeName, out type));
        }

        public bool HasField(HostType type, string name, string fieldType)
        {
            return Search(type, (current, isExact) => current.Definition.GetFields().Any(handle =>
            {
                var field = current.Reader.GetFieldDefinition(handle);
                return current.Reader.StringComparer.Equals(field.Name, name) &&
                       (!isExact || field.DecodeSignature(SignatureNames.Instance, null) == fieldType);
            }));
        }

        public bool HasMethod(HostType type, string name, MethodSignature<string> signature)
        {
            return Search(type, (current, isExact) => current.Definition.GetMethods().Any(handle =>
            {
                var method = current.Reader.GetMethodDefinition(handle);
                if (!current.Reader.StringComparer.Equals(method.Name, name)) return false;

                var candidate = method.DecodeSignature(SignatureNames.Instance, null);
                if (candidate.GenericParameterCount != signature.GenericParameterCount ||
                    candidate.ParameterTypes.Length != signature.ParameterTypes.Length ||
                    candidate.Header.IsInstance != signature.Header.IsInstance) return false;

                return !isExact || (candidate.ReturnType == signature.ReturnType &&
                                    candidate.ParameterTypes.SequenceEqual(signature.ParameterTypes));
            }));
        }

        /// <summary>
        ///     Searches a type and everything it inherits from. Behind a generic base type the signatures contain type
        ///     parameters, so only names and counts can be compared (<c>isExact</c> is <c>false</c>).
        /// </summary>
        private bool Search(HostType start, Func<HostType, bool, bool> predicate)
        {
            var pending = new Queue<(HostType Type, bool IsExact)>([(start, true)]);

            while (pending.TryDequeue(out var current))
            {
                var (type, isExact) = current;
                if (predicate(type, isExact)) return true;

                var parents = type.Definition.GetInterfaceImplementations()
                    .Where(_ => (type.Definition.Attributes & TypeAttributes.Interface) != 0)
                    .Select(x => type.Reader.GetInterfaceImplementation(x).Interface)
                    .Append(type.Definition.BaseType)
                    .Where(x => !x.IsNil);

                foreach (var parent in parents)
                {
                    var handle = parent;
                    var isParentExact = isExact;
                    if (handle.Kind == HandleKind.TypeSpecification)
                    {
                        isParentExact = false;
                        if (GetGenericDefinition(type.Reader, (TypeSpecificationHandle)handle) is not { } definition)
                            continue;
                        handle = definition;
                    }

                    if (handle.Kind == HandleKind.TypeDefinition)
                    {
                        pending.Enqueue((
                            new HostType(type.Reader, type.Reader.GetTypeDefinition((TypeDefinitionHandle)handle)),
                            isParentExact));
                        continue;
                    }

                    var name = SignatureNames.GetFullName(type.Reader, (TypeReferenceHandle)handle, out var scope);
                    // Every class ends at System.Object, whose members are always referenced on System.Object itself
                    if (name == "System.Object") continue;
                    if (scope.Kind != HandleKind.AssemblyReference) return true;

                    var assembly = type.Reader.GetString(
                        type.Reader.GetAssemblyReference((AssemblyReferenceHandle)scope).Name);

                    // The rest of the hierarchy can not be inspected, so the member may well exist
                    if (IsFramework(assembly) || !TryFindType(assembly, name, out var next) || next == null)
                        return true;

                    pending.Enqueue((next, isParentExact));
                }
            }

            return false;
        }

        private static unsafe HostAssembly? Load(string name)
        {
            try
            {
                var assembly = AppDomain.CurrentDomain.GetAssemblies()
                                   .FirstOrDefault(x => !x.IsDynamic && string.Equals(x.GetName().Name, name,
                                       StringComparison.OrdinalIgnoreCase))
                               ?? Assembly.Load(new AssemblyName(name));

                // Works without a file on disk (single-file apps). Assemblies in the default context are never unloaded.
                return assembly.TryGetRawMetadata(out var blob, out var length)
                    ? new HostAssembly(new MetadataReader(blob, length))
                    : null;
            }
            catch (Exception e) when (e is IOException or BadImageFormatException)
            {
                return null;
            }
        }
    }

    private sealed class HostAssembly
    {
        public HostAssembly(MetadataReader reader)
        {
            Reader = reader;
            foreach (var handle in reader.TypeDefinitions)
                Types[SignatureNames.GetFullName(reader, handle)] = handle;

            foreach (var handle in reader.ExportedTypes)
            {
                var type = reader.GetExportedType(handle);
                if (type.IsForwarder && type.Implementation.Kind == HandleKind.AssemblyReference)
                    Forwarders[SignatureNames.Join(reader.GetString(type.Namespace), reader.GetString(type.Name))] =
                        reader.GetString(reader.GetAssemblyReference((AssemblyReferenceHandle)type.Implementation).Name);
            }
        }

        public MetadataReader Reader { get; }

        public Dictionary<string, TypeDefinitionHandle> Types { get; } = new();

        /// <summary>Top level types that moved to another assembly.</summary>
        public Dictionary<string, string> Forwarders { get; } = new();
    }

    /// <summary>
    ///     Decodes signatures to type names without assembly names, so types that were forwarded still match.
    /// </summary>
    private sealed class SignatureNames : ISignatureTypeProvider<string, object?>
    {
        public static readonly SignatureNames Instance = new();

        public static string Join(string @namespace, string name)
        {
            return @namespace.Length == 0 ? name : $"{@namespace}.{name}";
        }

        public static string GetFullName(MetadataReader reader, TypeDefinitionHandle handle)
        {
            var type = reader.GetTypeDefinition(handle);
            var name = Join(reader.GetString(type.Namespace), reader.GetString(type.Name));
            var declaring = type.GetDeclaringType();
            return declaring.IsNil ? name : $"{GetFullName(reader, declaring)}+{name}";
        }

        public static string GetFullName(MetadataReader reader, TypeReferenceHandle handle, out EntityHandle scope)
        {
            var type = reader.GetTypeReference(handle);
            var name = Join(reader.GetString(type.Namespace), reader.GetString(type.Name));
            scope = type.ResolutionScope;
            return scope.Kind == HandleKind.TypeReference
                ? $"{GetFullName(reader, (TypeReferenceHandle)scope, out scope)}+{name}"
                : name;
        }

        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => $"System.{typeCode}";

        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) =>
            GetFullName(reader, handle);

        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) =>
            GetFullName(reader, handle, out _);

        public string GetTypeFromSpecification(MetadataReader reader, object? genericContext,
            TypeSpecificationHandle handle, byte rawTypeKind) =>
            reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        public string GetSZArrayType(string elementType) => $"{elementType}[]";
        public string GetArrayType(string elementType, ArrayShape shape) => $"{elementType}[{new string(',', shape.Rank - 1)}]";
        public string GetByReferenceType(string elementType) => $"{elementType}&";
        public string GetPointerType(string elementType) => $"{elementType}*";
        public string GetPinnedType(string elementType) => elementType;
        public string GetGenericTypeParameter(object? genericContext, int index) => $"!{index}";
        public string GetGenericMethodParameter(object? genericContext, int index) => $"!!{index}";

        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) =>
            $"{genericType}<{string.Join(", ", typeArguments)}>";

        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) =>
            isRequired ? $"{unmodifiedType} modreq({modifier})" : unmodifiedType;

        public string GetFunctionPointerType(MethodSignature<string> signature) =>
            $"delegate*<{string.Join(", ", signature.ParameterTypes.Append(signature.ReturnType))}>";
    }
}
