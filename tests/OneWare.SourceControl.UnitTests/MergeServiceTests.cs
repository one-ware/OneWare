using AvaloniaEdit.Document;
using Avalonia.Headless.XUnit;
using Xunit;

namespace OneWare.SourceControl.UnitTests;

public class MergeServiceTests
{
    private const string Conflict = "<<<<<<< HEAD\nours\n=======\ntheirs\n>>>>>>> branch\n";

    [AvaloniaTheory]
    [InlineData(MergeMode.KeepCurrent, "a\nours\nb\n")]
    [InlineData(MergeMode.KeepIncoming, "a\ntheirs\nb\n")]
    [InlineData(MergeMode.KeepBoth, "a\nours\ntheirs\nb\n")]
    public void KeepsSurroundingLines(MergeMode mode, string expected)
    {
        Assert.Equal(expected, Merge($"a\n{Conflict}b\n", mode));
        Assert.Equal(expected.Replace("\n", "\r\n"), Merge($"a\n{Conflict}b\n".Replace("\n", "\r\n"), mode));
    }

    [AvaloniaTheory]
    [InlineData(MergeMode.KeepCurrent, "ours\n")]
    [InlineData(MergeMode.KeepIncoming, "theirs\n")]
    [InlineData(MergeMode.KeepBoth, "ours\ntheirs\n")]
    public void MergesConflictInFirstAndLastLine(MergeMode mode, string expected)
    {
        Assert.Equal(expected, Merge(Conflict, mode));
        Assert.Equal(expected, Merge(Conflict.TrimEnd('\n'), mode));
    }

    [AvaloniaFact]
    public void MergesSeveralConflicts()
    {
        Assert.Equal("ours\nx\nours\n", Merge($"{Conflict}x\n{Conflict}", MergeMode.KeepCurrent));
    }

    [AvaloniaFact]
    public void DropsCommonVersionAndEmptySides()
    {
        const string text = "<<<<<<< HEAD\nours\n||||||| 123\nbase\n=======\n>>>>>>> branch\n";

        Assert.Equal("ours\n", Merge(text, MergeMode.KeepCurrent));
        Assert.Equal("", Merge(text, MergeMode.KeepIncoming));
        Assert.Equal("ours\n", Merge(text, MergeMode.KeepBoth));
    }

    [AvaloniaFact]
    public void IgnoresMarkersInsideOfLines()
    {
        Assert.Empty(MergeService.GetMerges(new TextDocument(
            "Title\n=======\nvar x = \"<<<<<<< HEAD\";\n=======\n>>>>>>> b\n")));
    }

    private static string Merge(string text, MergeMode mode)
    {
        var document = new TextDocument(text);
        foreach (var merge in Enumerable.Reverse(MergeService.GetMerges(document)))
            MergeService.Merge(document, merge, mode);
        return document.Text;
    }
}
