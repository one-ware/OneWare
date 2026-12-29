using System;
using System.IO;
using System.Linq;
using System.Text;
using OneWare.Essentials.Helpers;
using Xunit;

namespace OneWare.Essentials.UnitTests;

public class TextFileTests
{
    [Theory]
    [InlineData("utf-8 without preamble", new byte[] { 0x61, 0xC3, 0xBC })]
    [InlineData("utf-8 with preamble", new byte[] { 0xEF, 0xBB, 0xBF, 0x61, 0xC3, 0xBC })]
    [InlineData("utf-16", new byte[] { 0xFF, 0xFE, 0x61, 0x00, 0xFC, 0x00 })]
    [InlineData("utf-16 big endian", new byte[] { 0xFE, 0xFF, 0x00, 0x61, 0x00, 0xFC })]
    [InlineData("windows-1252", new byte[] { 0x61, 0xFC })]
    public void KeepsBytes(string name, byte[] bytes)
    {
        var content = TextFile.Decode(bytes);

        Assert.Equal("aü", content.Text);
        Assert.True(bytes.SequenceEqual(TextFile.Encode(content.Text, content.Encoding)), name);
    }

    [Fact]
    public void KeepsEveryLegacyByte()
    {
        var bytes = Enumerable.Range(0, 256).Select(x => (byte)x).ToArray();
        var content = TextFile.Decode(bytes);

        Assert.Equal(bytes, TextFile.Encode(content.Text, content.Encoding));
    }

    [Fact]
    public void UsesUtf8ForCharactersThatTheOldEncodingDoesNotKnow()
    {
        var content = TextFile.Decode([0x61, 0xFC]);
        var bytes = TextFile.Encode(content.Text + "→", content.Encoding);

        Assert.Equal("aü→", new UTF8Encoding(false, true).GetString(bytes));
    }

    [Fact]
    public void EmptyFileIsUtf8()
    {
        var content = TextFile.Decode([]);

        Assert.Equal("", content.Text);
        Assert.Equal(new byte[] { 0xC3, 0xBC }, TextFile.Encode("ü", content.Encoding));
    }
}
