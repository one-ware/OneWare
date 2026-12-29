using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using OneWare.Essentials.Models;

namespace OneWare.Output;

/// <summary>
///     Colors every line with the color of its <see cref="LineContext" />. Only looks at visible lines, so its cost
///     does not depend on the length of the output.
/// </summary>
public class LineContextColorizer(IReadOnlyList<LineContext> lines) : DocumentColorizingTransformer
{
    protected override void ColorizeLine(DocumentLine line)
    {
        var index = line.LineNumber - 1;
        if (line.IsDeleted || line.Length == 0 || index >= lines.Count || lines[index].LineColor is not { } color)
            return;

        ChangeLinePart(line.Offset, line.EndOffset, x => x.TextRunProperties.SetForegroundBrush(color));
    }
}
