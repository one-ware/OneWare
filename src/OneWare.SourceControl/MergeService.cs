using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using AvaloniaEdit.Utils;
using CommunityToolkit.Mvvm.Input;
using OneWare.Essentials.EditorExtensions;
using Pair = System.Collections.Generic.KeyValuePair<int, Avalonia.Controls.Control>;

namespace OneWare.SourceControl;

public enum MergeMode
{
    KeepCurrent,
    KeepIncoming,
    KeepBoth
}

public class MergeService : IBackgroundRenderer
{
    private const string StartMarker = "<<<<<<<";
    private const string BaseMarker = "|||||||";
    private const string MiddleMarker = "=======";
    private const string EndMarker = ">>>>>>>";

    private readonly TextEditor _textEditor;

    public IBrush BorderBrush = GetThemeBrush("ThemeBorderLowBrush");
    public IBrush CurrentBackgroundBrush = GetThemeBrush("SuccessLowBrush");

    public IBrush HeadBackgroundBrush = GetThemeBrush("InfoLowBrush");

    public MergeService(TextEditor textEditor, ElementGenerator elementGenerator)
    {
        _textEditor = textEditor;

        BorderPen = new Pen(Brushes.Transparent);

        textEditor.TextChanged += (_, _) =>
        {
            Merges = GetMerges(textEditor.Document);

            elementGenerator.Controls.Clear();

            foreach (var merge in Merges)
            {
                var stack = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Margin = new Thickness(30, _textEditor.FontSize / 7d, 10, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };

                stack.Children.Add(
                    new Button
                    {
                        Content = "Keep HEAD",
                        Command = new RelayCommand<MergeEntry>(MergeKeepCurrent),
                        CommandParameter = merge,
                        Classes = { "MergeButton" }
                    });

                stack.Children.Add(new TextBlock { Text = "|", Classes = { "MergeButtonSeparator" } });

                stack.Children.Add(
                    new Button
                    {
                        Content = "Keep Incoming",
                        Classes = { "MergeButton" },
                        Command = new RelayCommand<MergeEntry>(MergeKeepIncoming),
                        CommandParameter = merge
                    });

                stack.Children.Add(new TextBlock { Text = "|", Classes = { "MergeButtonSeparator" } });

                stack.Children.Add(
                    new Button
                    {
                        Content = "Keep Both",
                        Classes = { "MergeButton" },
                        Command = new RelayCommand<MergeEntry>(MergeKeepBoth),
                        CommandParameter = merge
                    });

                _textEditor.TextArea.TextView.Redraw();

                elementGenerator.Controls.Add(new Pair(textEditor.Document.GetLineByNumber(merge.StartLine).EndOffset, stack)!);
            }
        };
    }

    public Pen BorderPen { get; set; }

    private static IBrush GetThemeBrush(string key)
    {
        return Application.Current?.FindResource(key) as IBrush ?? Brushes.Transparent;
    }

    public List<MergeEntry> Merges { get; private set; } = new();

    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (_textEditor.Document != null)
            foreach (var merge in Merges)
            {
                DrawLine(merge.StartLine, HeadBackgroundBrush, textView, drawingContext);
                for (var i = merge.StartLine; i < merge.MidLine; i++)
                    DrawLine(i, HeadBackgroundBrush, textView, drawingContext);

                DrawLine(merge.EndLine, HeadBackgroundBrush, textView, drawingContext);
                for (var i = merge.MidLine + 1; i <= merge.EndLine; i++)
                    DrawLine(i, CurrentBackgroundBrush, textView, drawingContext);
            }
    }

    public void DrawLine(int line, IBrush brush, TextView textView, DrawingContext drawingContext)
    {
        var visualLine = textView.GetVisualLine(line);
        if (visualLine == null) return;

        var builder = new BackgroundGeometryBuilder();

        var linePosY = visualLine.VisualTop - textView.ScrollOffset.Y;
        var lineBottom = linePosY + visualLine.Height;

        var pixelSize = PixelSnapHelpers.GetPixelSize(textView);


        var x = PixelSnapHelpers.PixelAlign(0, pixelSize.Width);
        var y = PixelSnapHelpers.PixelAlign(linePosY, pixelSize.Height);
        var x2 = PixelSnapHelpers.PixelAlign(textView.Bounds.Width - pixelSize.Width, pixelSize.Width);
        var y2 = PixelSnapHelpers.PixelAlign(lineBottom, pixelSize.Height);

        builder.AddRectangle(textView, new Rect(new Point(x, y), new Point(x2, y2)));

        var geometry = builder.CreateGeometry();
        if (geometry != null) drawingContext.DrawGeometry(brush, BorderPen, geometry);
    }

    public void MergeKeepIncoming(MergeEntry? entry)
    {
        if (entry != null) Merge(entry, MergeMode.KeepIncoming);
    }

    public void MergeKeepCurrent(MergeEntry? entry)
    {
        if (entry != null) Merge(entry, MergeMode.KeepCurrent);
    }

    public void MergeKeepBoth(MergeEntry? entry)
    {
        if (entry != null) Merge(entry, MergeMode.KeepBoth);
    }

    public void Merge(MergeEntry entry, MergeMode mode)
    {
        Merge(_textEditor.Document, entry, mode);
    }

    public static void Merge(TextDocument document, MergeEntry entry, MergeMode mode)
    {
        var currentEnd = entry.BaseLine ?? entry.MidLine;
        var text = mode switch
        {
            MergeMode.KeepCurrent => GetLines(document, entry.StartLine + 1, currentEnd),
            MergeMode.KeepIncoming => GetLines(document, entry.MidLine + 1, entry.EndLine),
            _ => GetLines(document, entry.StartLine + 1, currentEnd) +
                 GetLines(document, entry.MidLine + 1, entry.EndLine)
        };

        var start = document.GetLineByNumber(entry.StartLine).Offset;
        var endLine = document.GetLineByNumber(entry.EndLine);
        document.Replace(start, endLine.Offset + endLine.TotalLength - start, text);
    }

    // Text of the lines including their line endings, without the end line
    private static string GetLines(TextDocument document, int startLine, int endLine)
    {
        var start = document.GetLineByNumber(startLine).Offset;
        return document.GetText(start, document.GetLineByNumber(endLine).Offset - start);
    }

    public static List<MergeEntry> GetMerges(TextDocument document)
    {
        var merges = new List<MergeEntry>();
        if (document.IndexOf(StartMarker, 0, document.TextLength, StringComparison.Ordinal) < 0) return merges;

        DocumentLine? start = null, middle = null, common = null;
        foreach (var line in document.Lines)
        {
            if (IsMarker(document, line, StartMarker))
            {
                start = line;
                middle = common = null;
            }
            else if (start != null && middle == null && IsMarker(document, line, BaseMarker)) common = line;
            else if (start != null && middle == null && IsMarker(document, line, MiddleMarker)) middle = line;
            else if (start != null && middle != null && IsMarker(document, line, EndMarker))
            {
                merges.Add(new MergeEntry(start.Offset, start.LineNumber, middle.Offset, middle.LineNumber,
                    line.Offset, line.LineNumber, common?.LineNumber));
                start = middle = common = null;
            }
        }

        return merges;
    }

    // Git writes the markers at the start of a line, followed by a space and a name or by nothing
    private static bool IsMarker(TextDocument document, DocumentLine line, string marker)
    {
        return line.Length >= marker.Length && document.GetCharAt(line.Offset) == marker[0] &&
               document.GetText(line.Offset, marker.Length) == marker &&
               (line.Length == marker.Length || document.GetCharAt(line.Offset + marker.Length) == ' ');
    }
}

public class MergeEntry
{
    public MergeEntry(int startIndex, int startLine, int midIndex, int midLine, int endIndex, int endLine,
        int? baseLine = null)
    {
        StartIndex = startIndex;
        StartLine = startLine;
        MidIndex = midIndex;
        MidLine = midLine;
        EndIndex = endIndex;
        EndLine = endLine;
        BaseLine = baseLine;
    }

    public int StartIndex { get; }
    public int StartLine { get; }
    public int MidIndex { get; }
    public int MidLine { get; }
    public int EndIndex { get; }
    public int EndLine { get; }

    /// <summary>Line of the common version that Git adds with merge.conflictStyle diff3.</summary>
    public int? BaseLine { get; }
}