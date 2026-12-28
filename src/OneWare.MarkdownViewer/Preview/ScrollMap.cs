namespace OneWare.MarkdownViewer.Preview;

/// <summary>
///     Converts positions between the editor (pixels) and the preview (block index, with the fraction inside of the
///     block). Known pairs are lined up, everything in between is interpolated.
/// </summary>
public sealed class ScrollMap
{
    private readonly List<(double Editor, double Preview)> _points = [(0, 0)];

    /// <param name="editorEnd">Height of the source.</param>
    /// <param name="previewEnd">Number of blocks.</param>
    /// <param name="anchors">Positions that belong together, in document order.</param>
    public ScrollMap(double editorEnd, double previewEnd, IEnumerable<(double Editor, double Preview)> anchors)
    {
        foreach (var anchor in anchors)
        {
            if (anchor.Editor >= editorEnd || anchor.Preview >= previewEnd) break;
            if (anchor.Editor > _points[^1].Editor && anchor.Preview > _points[^1].Preview) _points.Add(anchor);
        }

        _points.Add((Math.Max(0, editorEnd), Math.Max(0, previewEnd)));
    }

    public double ToPreview(double editorPosition)
    {
        return Interpolate(editorPosition, x => x.Editor, x => x.Preview);
    }

    public double ToEditor(double previewPosition)
    {
        return Interpolate(previewPosition, x => x.Preview, x => x.Editor);
    }

    /// <summary>
    ///     Within the last page the following pane moves towards its end, so both panes reach it together.
    /// </summary>
    /// <param name="target">Offset that lines up the content.</param>
    /// <param name="targetMaximum">Largest offset of the following pane.</param>
    /// <param name="offset">Offset of the leading pane.</param>
    /// <param name="maximum">Largest offset of the leading pane.</param>
    /// <param name="page">Height of the leading pane.</param>
    public static double AlignEnd(double target, double targetMaximum, double offset, double maximum, double page)
    {
        page = Math.Min(page, maximum);
        var progress = page <= 0 ? 0 : Math.Clamp(1 - (maximum - offset) / page, 0, 1);
        return Math.Clamp(target + progress * (targetMaximum - target), 0, Math.Max(0, targetMaximum));
    }

    private double Interpolate(double value, Func<(double Editor, double Preview), double> from,
        Func<(double Editor, double Preview), double> to)
    {
        var index = 1;
        while (index < _points.Count - 1 && value > from(_points[index])) index++;

        var (start, end) = (_points[index - 1], _points[index]);
        var length = from(end) - from(start);
        var progress = length <= 0 ? 0 : Math.Clamp((value - from(start)) / length, 0, 1);
        return to(start) + progress * (to(end) - to(start));
    }
}
