using OneWare.MarkdownViewer.Editing;
using Xunit;

namespace OneWare.MarkdownViewer.UnitTests;

public class MarkdownFormatterTests
{
    /// <summary>The selection is marked with { and }, a caret with |.</summary>
    [Theory]
    [InlineData(MarkdownFormat.Bold, "a {b} c", "a **{b}** c")]
    [InlineData(MarkdownFormat.Bold, "a **{b}** c", "a {b} c")]
    [InlineData(MarkdownFormat.Bold, "a {**b**} c", "a {b} c")]
    [InlineData(MarkdownFormat.Bold, "a { b }c", "a  **{b}** c")]
    [InlineData(MarkdownFormat.Bold, "a *{b}* c", "a ***{b}*** c")]
    [InlineData(MarkdownFormat.Bold, "|", "**|**")]
    [InlineData(MarkdownFormat.Bold, "**|**", "|")]
    [InlineData(MarkdownFormat.Italic, "a **{b}** c", "a ***{b}*** c")]
    [InlineData(MarkdownFormat.Italic, "a ***{b}*** c", "a **{b}** c")]
    [InlineData(MarkdownFormat.Italic, "a *{b}* c", "a {b} c")]
    [InlineData(MarkdownFormat.Code, "a {b} c", "a `{b}` c")]
    [InlineData(MarkdownFormat.Code, "a{b\nc}d", "```\n{ab\ncd}\n```")]
    [InlineData(MarkdownFormat.Heading, "text|", "# text|")]
    [InlineData(MarkdownFormat.Heading, "## te|xt", "### te|xt")]
    [InlineData(MarkdownFormat.Heading, "### text|", "text|")]
    [InlineData(MarkdownFormat.BulletList, "a\n{b\nc}\nd", "a\n{- b\n- c}\nd")]
    [InlineData(MarkdownFormat.BulletList, "{- b\n- c}", "{b\nc}")]
    [InlineData(MarkdownFormat.BulletList, "{b\n\nc\n}d", "{- b\n\n- c}\nd")]
    [InlineData(MarkdownFormat.BulletList, "- [ ] a|", "- a|")]
    [InlineData(MarkdownFormat.BulletList, "|", "- |")]
    [InlineData(MarkdownFormat.NumberedList, "{- b\n  - c}", "{1. b\n  2. c}")]
    [InlineData(MarkdownFormat.TaskList, "- a|", "- [ ] a|")]
    [InlineData(MarkdownFormat.TaskList, "- [x] a|", "a|")]
    [InlineData(MarkdownFormat.Quote, "a|", "> a|")]
    [InlineData(MarkdownFormat.Quote, "{> a\n> b}", "{a\nb}")]
    [InlineData(MarkdownFormat.Quote, "a|\r\nb", "> a|\r\nb")]
    [InlineData(MarkdownFormat.Link, "|", "[{text}](url)")]
    [InlineData(MarkdownFormat.Link, "a {b} c", "a [b]({url}) c")]
    [InlineData(MarkdownFormat.Link, "{https://one-ware.com}", "[{text}](https://one-ware.com)")]
    public void FormatsSelection(MarkdownFormat format, string before, string after)
    {
        var (text, start, length) = Parse(before);

        var edit = MarkdownFormatter.Apply(format, text, start, length);

        var expected = Parse(after);
        Assert.Equal(expected.Text, text.Remove(edit.Offset, edit.Length).Insert(edit.Offset, edit.Text));
        Assert.Equal((expected.Start, expected.Length), (edit.SelectionStart, edit.SelectionLength));
    }

    private static (string Text, int Start, int Length) Parse(string marked)
    {
        var caret = marked.IndexOf('|');
        if (caret >= 0) return (marked.Remove(caret, 1), caret, 0);

        var start = marked.IndexOf('{');
        var end = marked.IndexOf('}') - 1;
        return (marked.Replace("{", "").Replace("}", ""), start, end - start);
    }
}
