using System.Collections.ObjectModel;
using Avalonia.Threading;
using Avalonia.Media;
using AvaloniaEdit.Document;
using OneWare.Essentials.Models;
using OneWare.Essentials.ViewModels;

namespace OneWare.Output.ViewModels;

public abstract class OutputBaseViewModel : ExtendedTool
{
    private const int Maxoutputlength = 1000000;

    private const int Maxlinelength = 5000;

    private bool _autoScroll = true;

    private int _caretIndex;

    private int _currentLineLength;

    private int _currentLineNumber = 1;

    private bool _hasOutput;

    private bool _isLoading;

    private bool _wordWrap;

    private TextDocument _outputDocument = new();

    public OutputBaseViewModel(string iconKey) : base(iconKey)
    {
    }

    public TextDocument OutputDocument
    {
        get => _outputDocument;
        private set => SetProperty(ref _outputDocument, value);
    }

    public int CaretIndex
    {
        get => _caretIndex;
        set => SetProperty(ref _caretIndex, value);
    }

    public ObservableCollection<LineContext> LineContexts { get; } = new();

    public bool IsLoading
    {
        get => _isLoading;
        set => SetProperty(ref _isLoading, value);
    }

    public bool AutoScroll
    {
        get => _autoScroll;
        set => SetProperty(ref _autoScroll, value);
    }

    public bool WordWrap
    {
        get => _wordWrap;
        set => SetProperty(ref _wordWrap, value);
    }

    public bool HasOutput
    {
        get => _hasOutput;
        private set => SetProperty(ref _hasOutput, value);
    }

    public void WriteLine(string text, IBrush? textColor = null, IProjectRoot? owner = null)
    {
        Write(text + "\n", textColor, owner);
    }

    public void Write(string text, IBrush? textColor = null, IProjectRoot? owner = null)
    {
        if (string.IsNullOrEmpty(text)) return;

        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Write(text, textColor, owner));
            return;
        }

        OutputDocument.BeginUpdate();

        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                _currentLineNumber++;
                LineContexts.Add(new LineContext
                {
                    LineColor = textColor,
                    Owner = owner
                });
                _currentLineLength = 0;
            }
            else
            {
                _currentLineLength++;
            }

            if (_currentLineLength > Maxlinelength && i != text.Length - 1) text = text.Insert(i + 1, "\n");
        }

        OutputDocument.Insert(OutputDocument.TextLength, text);

        if (OutputDocument.TextLength > Maxoutputlength)
        {
            // Remove whole lines and more than needed, so this does not happen for every new line
            var firstLine = OutputDocument.GetLineByOffset(OutputDocument.TextLength - Maxoutputlength / 10 * 9);
            for (var i = Math.Min(firstLine.LineNumber - 1, LineContexts.Count); i > 0; i--) LineContexts.RemoveAt(0);
            OutputDocument.Remove(0, firstLine.Offset);
        }

        OutputDocument.EndUpdate();
        HasOutput = OutputDocument.TextLength > 0;
    }

    public void Clear()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(Clear);
            return;
        }

        OutputDocument.Text = "";
        OutputDocument.UndoStack.ClearAll();
        LineContexts.Clear();
        _currentLineNumber = 1;
        _currentLineLength = 0;
        HasOutput = false;
    }
}
