using System.Text.RegularExpressions;

namespace OneWare.MarkdownViewer.Preview;

/// <summary>A block of the markdown source, such as a paragraph, a list or a heading.</summary>
/// <param name="Line">Line number, starting at 1.</param>
/// <param name="HeadingKey">For headings the text without formatting, see <see cref="MarkdownBlocks.GetKey" />.</param>
public readonly record struct MarkdownBlock(int Line, string? HeadingKey = null);

/// <summary>Finds the blocks of a document and pairs them with the ones shown by the preview.</summary>
public static partial class MarkdownBlocks
{
    public static IReadOnlyList<MarkdownBlock> Parse(string markdown)
    {
        var blocks = new List<MarkdownBlock>();
        var fence = string.Empty;
        var paragraph = string.Empty;
        var isNewBlock = true;
        var isList = false;
        var number = 0;

        foreach (var span in markdown.AsSpan().EnumerateLines())
        {
            number++;
            var line = span.ToString();
            var fenceMatch = Fence().Match(line);

            if (fence.Length > 0)
            {
                // Closed by at least as many of the same characters
                if (!fenceMatch.Success || !fenceMatch.Groups[1].Value.StartsWith(fence)) continue;
                fence = string.Empty;
                isNewBlock = true;
                continue;
            }

            if (fenceMatch.Success)
            {
                fence = fenceMatch.Groups[1].Value;
                paragraph = string.Empty;
                isList = false;
                blocks.Add(new MarkdownBlock(number));
                continue;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                paragraph = string.Empty;
                isNewBlock = true;
                continue;
            }

            if (Heading().Match(line) is { Success: true } heading)
            {
                blocks.Add(new MarkdownBlock(number, GetKey(heading.Groups[1].Value)));
                paragraph = string.Empty;
                isNewBlock = true;
                isList = false;
                continue;
            }

            if (paragraph.Length > 0 && Underline().IsMatch(line))
            {
                blocks[^1] = blocks[^1] with { HeadingKey = GetKey(paragraph) };
                paragraph = string.Empty;
                isNewBlock = true;
                continue;
            }

            var isListItem = ListItem().IsMatch(line);
            if (!isNewBlock)
            {
                paragraph = string.Empty;
                continue;
            }

            isNewBlock = false;
            // Blank lines between the items or inside of an item do not end a list
            if (isList && (isListItem || char.IsWhiteSpace(line[0]))) continue;

            blocks.Add(new MarkdownBlock(number));
            isList = isListItem;
            paragraph = isListItem ? string.Empty : line.Trim();
        }

        return blocks;
    }

    /// <summary>
    ///     Pairs source lines with the blocks of the preview.
    /// </summary>
    /// <param name="source">Blocks of the source.</param>
    /// <param name="shown">The text of every shown block that is a heading, <c>null</c> for others.</param>
    /// <returns>Pairs in document order. Blocks without a certain counterpart are left out.</returns>
    public static IReadOnlyList<(int Line, int Index)> Match(IReadOnlyList<MarkdownBlock> source,
        IReadOnlyList<string?> shown)
    {
        var pairs = new List<(int Line, int Index)>();
        var (nextSource, nextShown) = (0, 0);

        for (var i = 0; i < shown.Count; i++)
        {
            if (shown[i] is not { } text || GetKey(text) is not { Length: > 0 } key) continue;

            // A heading that only one side has does not shift the others
            for (var j = nextSource; j < source.Count; j++)
            {
                if (source[j].HeadingKey != key) continue;

                AddBlocksBefore(j, i);
                pairs.Add((source[j].Line, i));
                (nextSource, nextShown) = (j + 1, i + 1);
                break;
            }
        }

        AddBlocksBefore(source.Count, shown.Count);
        return pairs;

        // The blocks between two headings belong together if both sides have the same number of them
        void AddBlocksBefore(int sourceEnd, int shownEnd)
        {
            var count = sourceEnd - nextSource;
            if (count != shownEnd - nextShown) return;
            for (var i = 0; i < count; i++) pairs.Add((source[nextSource + i].Line, nextShown + i));
        }
    }

    /// <summary>Letters and digits only, so formatting in the source makes no difference.</summary>
    public static string GetKey(string text)
    {
        text = Image().Replace(text, string.Empty);
        text = Link().Replace(text, "$1");
        return string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    }

    [GeneratedRegex(@"^ {0,3}(`{3,}|~{3,})")]
    private static partial Regex Fence();

    [GeneratedRegex(@"^ {0,3}#{1,6}[ \t]+(.+)$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^ {0,3}(=+|-+)[ \t]*$")]
    private static partial Regex Underline();

    [GeneratedRegex(@"^ {0,3}(?:[-*+]|\d+[.)])[ \t]+\S")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"!\[[^\]]*\]\([^)]*\)")]
    private static partial Regex Image();

    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex Link();
}
