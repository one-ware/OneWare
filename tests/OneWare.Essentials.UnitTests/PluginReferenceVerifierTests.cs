using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using OneWare.Essentials.Models;
using OneWare.Essentials.PackageManager.Compatibility;
using Xunit;

namespace OneWare.Essentials.UnitTests;

public sealed class PluginReferenceVerifierTests : IDisposable
{
    private const string Essentials = "OneWare.Essentials";
    private const string ManifestType = "PluginManifest";
    private const string ManifestNamespace = "OneWare.Essentials.PackageManager.Compatibility";

    private readonly string _directory = Directory.CreateTempSubdirectory("oneware-verifier").FullName;

    public void Dispose()
    {
        Directory.Delete(_directory, true);
    }

    [Fact]
    public void AcceptsExistingMethod()
    {
        Assert.Empty(Verify(Reference("TryParseVersion", s => s.MethodSignature().Parameters(2,
            r => r.Type().Boolean(), p =>
            {
                p.AddParameter().Type().String();
                p.AddParameter().Type(true).Type(VersionReference(), false);
            }))));
    }

    [Fact]
    public void ReportsRemovedMethod()
    {
        var missing = Assert.Single(Verify(Reference("Removed", s => s.MethodSignature()
            .Parameters(1, r => r.Void(), p => p.AddParameter().Type().Int32()))));

        Assert.Equal(Essentials, missing.HostAssembly);
        Assert.Equal($"{ManifestNamespace}.{ManifestType}.Removed(System.Int32)", missing.Api);
        Assert.True(missing.IsOwnCode);
    }

    [Fact]
    public void ReportsChangedParameterType()
    {
        Assert.Single(Verify(Reference("Load", s => s.MethodSignature()
            .Parameters(1, r => r.Void(), p => p.AddParameter().Type().Int32()))));
    }

    [Fact]
    public void ReportsRemovedField()
    {
        Assert.EndsWith(".RemovedField", Assert.Single(Verify(Reference("RemovedField",
            s => s.Field().Type().String()))).Api);
    }

    [Fact]
    public void ReportsRemovedTypeOnce()
    {
        var missing = Assert.Single(Verify(Reference("Any", s => s.Field().Type().String(), "RemovedType")));

        Assert.Equal($"{ManifestNamespace}.RemovedType", missing.Api);
    }

    [Fact]
    public void IgnoresAssembliesThatAreNotPartOfTheHost()
    {
        Assert.Empty(Verify(Reference("Any", s => s.Field().Type().String(), "Any", "Some.Other.Plugin")));
    }

    [Fact]
    public void AcceptsRealAssembliesBuiltAgainstTheHost()
    {
        // This test assembly and the plugins use generics, inherited members, nested types and type forwarders
        Assert.Empty(PluginReferenceVerifier.FindMissingApis([typeof(PluginReferenceVerifierTests).Assembly.Location])
            .Select(x => x.Api));
        Assert.Empty(PluginReferenceVerifier.FindMissingApis([typeof(IPlugin).Assembly.Location]).Select(x => x.Api));
    }

    [Fact]
    public void CheckCompatibilityPath_RejectsPluginThatUsesRemovedApi()
    {
        Reference("Removed", s => s.MethodSignature().Parameters(0, r => r.Void(), _ => { }));
        File.WriteAllText(Path.Combine(_directory, PluginManifest.FileName),
            """{ "manifestVersion": 1, "dependencies": {} }""");

        var report = PluginCompatibilityChecker.CheckCompatibilityPath(_directory, new Dictionary<string, Version>());

        Assert.False(report.IsCompatible);
        Assert.Equal(CompatibilityRecordKind.MissingApi, Assert.Single(report.Issues).Kind);
        Assert.Contains(".Removed()", report.Report);
    }

    private static IReadOnlyList<MissingApi> Verify(string file)
    {
        return PluginReferenceVerifier.FindMissingApis([file]);
    }

    private MetadataBuilder _metadata = new();

    private TypeReferenceHandle VersionReference()
    {
        var runtime = AddAssembly("System.Runtime");
        return _metadata.AddTypeReference(runtime, _metadata.GetOrAddString("System"),
            _metadata.GetOrAddString("Version"));
    }

    private AssemblyReferenceHandle AddAssembly(string name)
    {
        return _metadata.AddAssemblyReference(_metadata.GetOrAddString(name), new Version(1, 0, 0, 0), default, default,
            default, default);
    }

    /// <summary>
    ///     Writes an assembly whose only content is a reference to one member of <paramref name="type" />.
    /// </summary>
    private string Reference(string member, Action<BlobEncoder> signature, string type = ManifestType,
        string assembly = Essentials)
    {
        _metadata = new MetadataBuilder();
        _metadata.AddModule(0, _metadata.GetOrAddString("Plugin.dll"), _metadata.GetOrAddGuid(Guid.NewGuid()), default,
            default);
        _metadata.AddAssembly(_metadata.GetOrAddString("Plugin"), new Version(1, 0, 0, 0), default, default,
            default(AssemblyFlags), AssemblyHashAlgorithm.None);
        _metadata.AddTypeDefinition(default, default, _metadata.GetOrAddString("<Module>"), default,
            MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));

        var typeReference = _metadata.AddTypeReference(AddAssembly(assembly),
            _metadata.GetOrAddString(ManifestNamespace), _metadata.GetOrAddString(type));
        var blob = new BlobBuilder();
        signature(new BlobEncoder(blob));
        _metadata.AddMemberReference(typeReference, _metadata.GetOrAddString(member), _metadata.GetOrAddBlob(blob));

        var image = new BlobBuilder();
        new ManagedPEBuilder(PEHeaderBuilder.CreateLibraryHeader(), new MetadataRootBuilder(_metadata),
            new BlobBuilder()).Serialize(image);

        var file = Path.Combine(_directory, "Plugin.dll");
        File.WriteAllBytes(file, image.ToArray());
        return file;
    }
}
