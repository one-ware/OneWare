using System.Text;
using System.Text.RegularExpressions;

namespace OneWare.MarkdownViewer.Editing;

public enum MarkdownFormat
{
    Bold,
    Italic,
    Code,
    Heading,
    BulletList,
    NumberedList,
    TaskList,
    Quote,
    Link
}

/// <summary>Replaces a part of the text and selects something in the result.</summary>
public readonly record struct MarkdownEdit(int Offset, int Length, string Text, int SelectionStart,
    int SelectionLength);

/// <summary>Applies or removes markdown formatting around a selection.</summary>
public static partial class MarkdownFormatter
{
    private const string UrlPlaceholder = "url";
    private const string TextPlaceholder = "text";

    public static MarkdownEdit Apply(MarkdownFormat format, string text, int start, int length)
    {
        return format switch
        {
            MarkdownFormat.Bold => ToggleInline(text, start, length, "**"),
            MarkdownFormat.Italic => ToggleInline(text, start, length, "*"),
            MarkdownFormat.Code => text.AsSpan(start, length).Contains('\n')
                ? WrapCodeBlock(text, start, length)
                : ToggleInline(text, start, length, "`"),
            MarkdownFormat.Link => InsertLink(text, start, length),
            _ => ToggleLines(format, text, start, length)
        };
    }

    private static MarkdownEdit ToggleInline(string text, int start, int length, string marker)
    {
        // Markers next to whitespace are not recognized
        while (length > 0 && char.IsWhiteSpace(text[start]))
        {
            start++;
            length--;
        }

        while (length > 0 && char.IsWhiteSpace(text[start + length - 1])) length--;

        var end = start + length;
        var size = marker.Length;

        // Selected without the markers: **[text]**
        if (HasMarker(CountRun(text, start - 1, -1, marker[0]), size) &&
            HasMarker(CountRun(text, end, 1, marker[0]), size))
            return new MarkdownEdit(start - size, length + 2 * size, text.Substring(start, length), start - size,
                length);

        // Selected with the markers: [**text**]
        if (length > 2 * size && HasMarker(CountRun(text, start, 1, marker[0]), size) &&
            HasMarker(CountRun(text, end - 1, -1, marker[0]), size))
            return new MarkdownEdit(start, length, text.Substring(start + size, length - 2 * size), start,
                length - 2 * size);

        return new MarkdownEdit(start, length, marker + text.Substring(start, length) + marker, start + size, length);
    }

    // "***" is bold and italic, "**" only bold
    private static bool HasMarker(int run, int size)
    {
        return size == 1 ? run % 2 == 1 : run >= size;
    }

    private static int CountRun(string text, int index, int direction, char c)
    {
        var count = 0;
        for (; index >= 0 && index < text.Length && text[index] == c; index += direction) count++;
        return count;
    }

    private static MarkdownEdit WrapCodeBlock(string text, int start, int length)
    {
        var (lineStart, lineEnd) = GetLines(text, start, length);
        var newLine = text.Contains("\r\n") ? "\r\n" : "\n";
        var content = text[lineStart..lineEnd];
        var opening = "```" + newLine;
        return new MarkdownEdit(lineStart, content.Length, opening + content + newLine + "```",
            lineStart + opening.Length, content.Length);
    }

    private static MarkdownEdit InsertLink(string text, int start, int length)
    {
        var selected = text.Substring(start, length);

        if (length > 0 && Uri.TryCreate(selected, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            return new MarkdownEdit(start, length, $"[{TextPlaceholder}]({selected})", start + 1,
                TextPlaceholder.Length);

        if (length > 0)
            return new MarkdownEdit(start, length, $"[{selected}]({UrlPlaceholder})", start + length + 3,
                UrlPlaceholder.Length);

        return new MarkdownEdit(start, 0, $"[{TextPlaceholder}]({UrlPlaceholder})", start + 1,
            TextPlaceholder.Length);
    }

    private static MarkdownEdit ToggleLines(MarkdownFormat format, string text, int start, int length)
    {
        var (lineStart, lineEnd) = GetLines(text, start, length);
        var original = text[lineStart..lineEnd];
        var lines = original.Split('\n');

        // Blank lines between others stay blank, a single one gets the prefix
        bool IsSkipped(string line) => lines.Length > 1 && string.IsNullOrWhiteSpace(line);

        var affected = lines.Where(x => !IsSkipped(x)).ToArray();
        var remove = affected.Length > 0 && affected.All(x => GetPrefix(format).IsMatch(x));
        var headingLevel = affected.Length == 0 ? 0 : HeadingPrefix().Match(affected[0]).Groups[1].Length;
        var number = 1;

        var result = new StringBuilder();
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) result.Append('\n');
            result.Append(IsSkipped(lines[i]) ? lines[i] : FormatLine(lines[i]));
        }

        // A caret stays behind the text it was at, a selection covers the changed lines
        var newText = result.ToString();
        return length == 0
            ? new MarkdownEdit(lineStart, original.Length, newText,
                Math.Max(lineStart, start + newText.Length - original.Length), 0)
            : new MarkdownEdit(lineStart, original.Length, newText, lineStart, newText.Length);

        string FormatLine(string line)
        {
            if (format == MarkdownFormat.Heading)
            {
                // No heading -> # -> ## -> ### -> no heading
                var content = HeadingPrefix().Replace(line, string.Empty);
                return headingLevel >= 3 ? content : new string('#', headingLevel + 1) + " " + content;
            }

            if (remove) return GetPrefix(format).Replace(line, "$1", 1);
            if (format == MarkdownFormat.Quote) return "> " + line;

            // Replaces another kind of list
            var match = AnyListPrefix().Match(line);
            var indentation = match.Groups[1].Value;
            var prefix = format switch
            {
                MarkdownFormat.NumberedList => $"{number++}. ",
                MarkdownFormat.TaskList => "- [ ] ",
                _ => "- "
            };
            return indentation + prefix + line[match.Length..];
        }
    }

    private static (int Start, int End) GetLines(string text, int start, int length)
    {
        var end = start + length;
        // A selection up to the start of a line does not include that line
        if (length > 0 && text[end - 1] == '\n') end--;

        var lineStart = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        var lineEnd = text.IndexOf('\n', end);
        if (lineEnd < 0) lineEnd = text.Length;
        if (lineEnd > lineStart && text[lineEnd - 1] == '\r') lineEnd--;
        return (lineStart, lineEnd);
    }

    private static Regex GetPrefix(MarkdownFormat format)
    {
        return format switch
        {
            MarkdownFormat.BulletList => BulletPrefix(),
            MarkdownFormat.NumberedList => NumberPrefix(),
            MarkdownFormat.TaskList => TaskPrefix(),
            MarkdownFormat.Quote => QuotePrefix(),
            _ => HeadingPrefix()
        };
    }

    [GeneratedRegex(@"^(#{1,6})[ \t]+")]
    private static partial Regex HeadingPrefix();

    [GeneratedRegex(@"^([ \t]*)[-*+] (?!\[[ xX]\] )")]
    private static partial Regex BulletPrefix();

    [GeneratedRegex(@"^([ \t]*)\d+[.)] ")]
    private static partial Regex NumberPrefix();

    [GeneratedRegex(@"^([ \t]*)[-*+] \[[ xX]\] ")]
    private static partial Regex TaskPrefix();

    [GeneratedRegex(@"^([ \t]*)> ?")]
    private static partial Regex QuotePrefix();

    [GeneratedRegex(@"^([ \t]*)(?:[-*+] \[[ xX]\] |[-*+] |\d+[.)] )?")]
    private static partial Regex AnyListPrefix();
}
