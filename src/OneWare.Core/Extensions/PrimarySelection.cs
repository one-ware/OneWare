using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using AvaloniaEdit;
using Microsoft.Extensions.Logging;
using OneWare.Essentials.Services;

namespace OneWare.Core.Extensions;

/// <summary>
///     The clipboard of selected text on X11: selecting text with the mouse fills it and the middle mouse button
///     inserts it. Avalonia does this for its own text boxes, this adds it to the code editor.
/// </summary>
public static class PrimarySelection
{
    public static async Task HandlePointerReleasedAsync(TextEditor editor, PointerReleasedEventArgs e)
    {
        // Null where the platform has no such clipboard
        if (TopLevel.GetTopLevel(editor)?.TryGetClipboard(ClipboardType.PrimarySelection) is not { } clipboard) return;

        try
        {
            switch (e.InitialPressMouseButton)
            {
                case MouseButton.Left when !editor.TextArea.Selection.IsEmpty:
                    await clipboard.SetTextAsync(editor.TextArea.Selection.GetText());
                    break;
                case MouseButton.Middle when !editor.IsReadOnly &&
                                             editor.GetPositionFromPoint(e.GetPosition(editor)) is { } position:
                    var offset = editor.Document.GetOffset(position.Location);
                    if (await clipboard.TryGetTextAsync() is { Length: > 0 } text) Insert(editor, offset, text);
                    break;
            }
        }
        catch (Exception ex)
        {
            ContainerLocator.Container?.Resolve<ILogger>()?.LogDebug(ex, "Primary selection is not available");
        }
    }

    internal static void Insert(TextEditor editor, int offset, string text)
    {
        // The document can be shorter by now, reading the clipboard takes a moment
        if (offset > editor.Document.TextLength) return;

        var newLine = editor.Document.LineCount > 1 && editor.Document.Text.Contains("\r\n") ? "\r\n" : "\n";
        text = text.Replace("\r\n", "\n").Replace("\n", newLine);

        editor.TextArea.ClearSelection();
        editor.Document.Insert(offset, text);
        editor.CaretOffset = offset + text.Length;
    }
}
