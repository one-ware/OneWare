using System;
using System.Collections.Generic;
using System.IO;
using System.Formats.Tar;
using OneWare.Core.Services;
using Xunit;

namespace OneWare.Studio.Desktop.UnitTests;

public class ArchiveExtractionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "oneware-extract-" + Guid.NewGuid().ToString("N"));
    private readonly string _target;
    private readonly string _outside;

    public ArchiveExtractionTests()
    {
        _target = Path.Combine(_root, "package");
        _outside = Path.Combine(_root, "outside");
        Directory.CreateDirectory(_target);
        Directory.CreateDirectory(_outside);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch
        {
            // Best effort cleanup.
        }
    }

    [Fact]
    public void ExtractArchive_KeepsLinksThatStayInside()
    {
        if (OperatingSystem.IsWindows()) return;

        var archive = CreateTar(
            Dir("lib"),
            File("lib/libfoo.so.1", "binary"),
            Link("lib/libfoo.so", "libfoo.so.1"),
            Dir("bin"),
            Link("bin/lib", "../lib"));

        HttpService.ExtractArchive(archive, _target);

        Assert.Equal("libfoo.so.1", new FileInfo(Path.Combine(_target, "lib/libfoo.so")).LinkTarget);
        Assert.Equal("binary", System.IO.File.ReadAllText(Path.Combine(_target, "bin/lib/libfoo.so")));
    }

    [Fact]
    public void ExtractArchive_DoesNotWriteThroughALinkPointingOutside()
    {
        if (OperatingSystem.IsWindows()) return;

        var skipped = new List<string>();
        var archive = CreateTar(
            Link("escape", _outside),
            File("escape/.bashrc", "pwned"));

        // SharpCompress itself refuses link targets that leave the directory as text.
        Assert.ThrowsAny<Exception>(() => HttpService.ExtractArchive(archive, _target, skipped.Add));

        Assert.False(System.IO.File.Exists(Path.Combine(_outside, ".bashrc")));
    }

    [Fact]
    public void ExtractArchive_ResolvesDotDotThroughLinksLikeTheFileSystem()
    {
        if (OperatingSystem.IsWindows()) return;

        // "self/.." looks like the package root as text, but "self" is the package root itself,
        // so the file system resolves "up/.." one level above the package.
        var archive = CreateTar(
            Link("self", "."),
            Link("up", "self/.."),
            File("up/outside/evil", "pwned"));

        var skipped = new List<string>();
        HttpService.ExtractArchive(archive, _target, skipped.Add);

        Assert.False(System.IO.File.Exists(Path.Combine(_outside, "evil")));
        Assert.Null(new DirectoryInfo(Path.Combine(_target, "up")).LinkTarget);
        Assert.Single(skipped);
    }

    private string CreateTar(params TarEntry[] entries)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".tar");
        using var stream = System.IO.File.Create(path);
        using var writer = new TarWriter(stream, TarEntryFormat.Pax);
        foreach (var entry in entries) writer.WriteEntry(entry);
        return path;
    }

    private static TarEntry Dir(string name) => new PaxTarEntry(TarEntryType.Directory, name);

    private static TarEntry Link(string name, string target) =>
        new PaxTarEntry(TarEntryType.SymbolicLink, name) { LinkName = target };

    private static TarEntry File(string name, string content) =>
        new PaxTarEntry(TarEntryType.RegularFile, name)
        {
            DataStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(content))
        };
}
