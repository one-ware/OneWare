using System.Reactive.Linq;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit.Document;
using ColorTextBlock.Avalonia;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using OneWare.Core.Services;
using OneWare.Essentials.LanguageService;
using OneWare.Essentials.Services;
using OneWare.Essentials.ViewModels;
using OneWare.MarkdownViewer.ViewModels;
using OneWare.MarkdownViewer.Views;
using Xunit;

namespace OneWare.MarkdownViewer.UnitTests;

public sealed class MarkdownEditViewTests : IDisposable
{
    private readonly ISettingsService _settingsService = Substitute.For<ISettingsService>();
    private MarkdownEditViewModel _viewModel = null!;
    private MarkdownEditView _view = null!;
    private Window? _window;

    public void Dispose()
    {
        _window?.Close();
    }

    [AvaloniaFact]
    public void PreviewFollowsEditor()
    {
        Open(CreateDocument());

        ScrollEditorTo("## Section 20");

        AssertHeadingOnTop("Section 20");
    }

    [AvaloniaFact]
    public void EditorFollowsPreview()
    {
        Open(CreateDocument());

        for (var i = 0; i < 30; i++) Wheel(_view.FindControl<Control>("Preview")!, -1);

        var preview = GetPreviewScrollViewer();
        var heading = GetHeadings().MinBy(x => Math.Abs(GetTop(x)))!;
        var line = _viewModel.Editor.Document.Lines.First(x =>
            _viewModel.Editor.Document.GetText(x) == "## " + heading.Text);
        Assert.True(preview.Offset.Y > 100);
        Assert.Equal(GetTop(heading),
            _viewModel.Editor.TextArea.TextView.GetVisualTopByDocumentLine(line.LineNumber) -
            _viewModel.Editor.VerticalOffset, 60.0);

        // The editor does not move the preview back
        var offset = preview.Offset.Y;
        Layout();
        Assert.Equal(offset, preview.Offset.Y);
    }

    [AvaloniaFact]
    public void PanesReachTheStartTogether()
    {
        Open(CreateDocument());
        Assert.Equal(0, GetPreviewScrollViewer().Offset.Y);

        for (var i = 0; i < 5; i++) Wheel(_view.FindControl<Control>("Preview")!, -1);
        Assert.True(_viewModel.Editor.VerticalOffset > 0);
        for (var i = 0; i < 10; i++) Wheel(_view.FindControl<Control>("Preview")!, 1);
        Assert.Equal(0, _viewModel.Editor.VerticalOffset);

        ScrollEditorTo("## Section 20");
        _viewModel.Editor.ScrollToVerticalOffset(0);
        Layout();
        Assert.Equal(0, GetPreviewScrollViewer().Offset.Y);
    }

    [AvaloniaFact]
    public async Task ScrollThumbStaysAtPointer()
    {
        Open(CreateDocument());
        var preview = GetPreviewScrollViewer();
        var thumb = preview.GetVisualDescendants().OfType<ScrollBar>()
            .First(x => x.Orientation == Orientation.Vertical && x.TemplatedParent == preview)
            .GetVisualDescendants().OfType<Thumb>().First();

        // The height of the document is exact after all blocks were laid out in the background
        var document = preview.GetVisualDescendants().OfType<ItemsControl>().First();
        for (var i = 0; i < 300 && document.GetRealizedContainers().Count() < document.ItemCount; i++)
        {
            await Task.Delay(10);
            Layout();
        }

        await Task.Delay(50);
        Layout();
        Assert.Equal(document.ItemCount, document.GetRealizedContainers().Count());

        var height = thumb.Bounds.Height;
        var pointer = GetCenter();
        _window!.MouseDown(pointer, MouseButton.Left);
        for (var i = 0; i < 60; i++)
        {
            pointer = pointer.WithY(pointer.Y + (i < 30 ? 8 : -8));
            _window.MouseMove(pointer, RawInputModifiers.LeftMouseButton);
            Layout();

            Assert.Equal(height, thumb.Bounds.Height, 1.0);
            Assert.Equal(pointer.Y, GetCenter().Y, 2.0);
        }

        _window.MouseUp(pointer, MouseButton.Left);
        return;

        Point GetCenter() => thumb.TranslatePoint(thumb.Bounds.WithX(0).WithY(0).Center, _window!)!.Value;
    }

    [AvaloniaFact]
    public void PanesReachTheEndTogether()
    {
        Open(CreateDocument());

        _viewModel.Editor.ScrollToVerticalOffset(double.MaxValue);
        _viewModel.Editor.ScrollToEnd();
        Layout();

        var preview = GetPreviewScrollViewer();
        Assert.Equal(preview.Extent.Height - preview.Viewport.Height, preview.Offset.Y, 1.0);
    }

    [AvaloniaFact]
    public async Task StaysAlignedWhileTyping()
    {
        Open(CreateDocument());
        ScrollEditorTo("## Section 20");

        _viewModel.Editor.Document.Insert(0, "New paragraph\n\nAnother one\n\n");
        await WaitAsync(() => _viewModel.MarkdownText!.StartsWith("New"));

        // Synchronizing again has nothing left to move
        var offset = GetPreviewScrollViewer().Offset.Y;
        Assert.True(GetTop(GetHeadings().Single(x => x.Text == "Section 20")) > 2);
        _viewModel.IsSyncScrollEnabled = false;
        _viewModel.IsSyncScrollEnabled = true;
        Layout();
        Assert.Equal(offset, GetPreviewScrollViewer().Offset.Y);
    }

    [AvaloniaFact]
    public void DoesNotFollowWhenTurnedOff()
    {
        Open(CreateDocument());
        _viewModel.IsSyncScrollEnabled = false;

        ScrollEditorTo("## Section 20");
        Assert.Equal(0, GetPreviewScrollViewer().Offset.Y);
        _settingsService.Received().SetSettingValue(MarkdownEditViewModel.SyncScrollSettingKey, false);

        _viewModel.IsSyncScrollEnabled = true;
        Layout();
        AssertHeadingOnTop("Section 20");
    }

    [AvaloniaFact]
    public void AlignsPreviewThatWasHidden()
    {
        Open(CreateDocument(), 0);
        Assert.Null(_viewModel.MarkdownText);
        ScrollEditorTo("## Section 20");

        _viewModel.ViewModeIndex = 1;
        Layout();

        AssertHeadingOnTop("Section 20");
        _settingsService.Received().SetSettingValue(MarkdownEditViewModel.ViewModeSettingKey, 1);
    }

    [AvaloniaFact]
    public void LongDocumentsFollowPrecisely()
    {
        Open(CreateDocument(1500));

        foreach (var section in new[] { 1000, 200, 1400, 1399 })
        {
            ScrollEditorTo($"## Section {section}");
            AssertHeadingOnTop($"Section {section}");
        }
    }

    [AvaloniaFact]
    public void FollowsParagraphsWithoutHeadings()
    {
        Open(string.Concat(Enumerable.Range(0, 60).Select(x =>
            x % 2 == 0 ? $"Paragraph {x}\n\n" : "```text\n1\n2\n3\n4\n5\n6\n7\n8\n```\n\n")));

        ScrollEditorTo("Paragraph 30");

        var paragraph = GetPreviewScrollViewer().GetVisualDescendants().OfType<CTextBlock>()
            .Single(x => x.Text == "Paragraph 30");
        Assert.InRange(GetTop(paragraph), -2, 2);
    }

    [AvaloniaFact]
    public void FollowsSmoothlyInBothDirections()
    {
        Open(CreateDocument());
        var preview = GetPreviewScrollViewer();
        var last = 0.0;

        for (var offset = 0.0; offset < _viewModel.Editor.ExtentHeight - _viewModel.Editor.ViewportHeight; offset += 40)
        {
            _viewModel.Editor.ScrollToVerticalOffset(offset);
            Layout();
            Assert.True(preview.Offset.Y >= last - 1, $"moved back at {offset}: {last} -> {preview.Offset.Y}");
            last = preview.Offset.Y;
        }

        var editorOffset = _viewModel.Editor.VerticalOffset;
        for (var i = 0; i < 200 && preview.Offset.Y > 0; i++)
        {
            Wheel(_view.FindControl<Control>("Preview")!, 1);
            Assert.True(_viewModel.Editor.VerticalOffset <= editorOffset + 1);
            editorOffset = _viewModel.Editor.VerticalOffset;
        }

        Assert.Equal(0, editorOffset);
    }

    [AvaloniaFact]
    public void ShortcutsFormatSelection()
    {
        Open("some text");
        _viewModel.Editor.Select(5, 4);
        _viewModel.Editor.TextArea.Focus();

        _window!.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.Control);
        Assert.Equal("some **text**", _viewModel.Editor.Text);
        _window!.KeyPressQwerty(PhysicalKey.I, RawInputModifiers.Control);
        Assert.Equal("some ***text***", _viewModel.Editor.Text);
        Assert.Equal("text", _viewModel.Editor.SelectedText);

        _viewModel.Editor.Undo();
        Assert.Equal("some **text**", _viewModel.Editor.Text);
    }

    [AvaloniaFact]
    public void ReadOnlyDocumentsCannotBeFormatted()
    {
        Open("text");
        var button = _view.FindControl<Button>("BoldButton")!;
        Assert.True(button.IsEffectivelyEnabled);

        _viewModel.IsReadOnly = true;

        Assert.False(button.IsEffectivelyEnabled);
    }

    [AvaloniaTheory]
    [InlineData(700, true, true)]
    [InlineData(340, true, false)]
    [InlineData(220, false, false)]
    public void ToolbarFitsNarrowDocuments(double width, bool showsText, bool showsLists)
    {
        Open("text", width: width);

        Assert.Equal(showsText, _view.FindControl<Control>("TextTools")!.IsEffectivelyVisible);
        Assert.Equal(showsLists, _view.FindControl<Control>("ListTools")!.IsEffectivelyVisible);
        var controls = _view.FindControl<Border>("Toolbar")!.GetVisualDescendants().OfType<Button>()
            .Where(x => x.IsEffectivelyVisible)
            .Select(x => new Rect(x.TranslatePoint(default, _view)!.Value, x.Bounds.Size))
            .OrderBy(x => x.X).ToArray();
        Assert.All(controls, x => Assert.True(x.X >= 0 && x.Right <= width));
        Assert.All(controls.Zip(controls.Skip(1)), x => Assert.True(x.First.Right <= x.Second.X));
    }

    [AvaloniaFact]
    public void JumpingToLineShowsEditor()
    {
        Open("text", 2);
        Assert.False(_viewModel.ShowEditor);

        _viewModel.JumpToLine(1);

        Assert.True(_viewModel.ShowEditor);
        _settingsService.DidNotReceive().SetSettingValue(MarkdownEditViewModel.ViewModeSettingKey, Arg.Any<object>());
    }

    private static string CreateDocument(int sections = 40)
    {
        // Code blocks and paragraphs have different heights on both sides
        var text = new StringBuilder("# Title\n\n");
        for (var i = 1; i <= sections; i++)
        {
            text.Append($"## Section {i}\n\n");
            if (i % 3 == 0) text.Append("```text\n# no heading\nline\nline\nline\n```\n\n");
            else if (i % 3 == 1) text.Append("one\ntwo\nthree\nfour\nfive\nsix\nseven\n\n");
            else text.Append("- a\n- b\n\nA paragraph that is a bit longer than the others are in this file.\n\n");
        }

        return text.ToString();
    }

    private void Open(string text, int viewMode = 1, double width = 900)
    {
        _settingsService.GetSettingValue<int>(MarkdownEditViewModel.ViewModeSettingKey).Returns(viewMode);
        _settingsService.GetSettingValue<bool>(MarkdownEditViewModel.SyncScrollSettingKey).Returns(true);
        _settingsService.GetSettingObservable<int>("Editor_IndentationSize").Returns(Observable.Return(4));
        var languageManager = Substitute.For<ILanguageManager>();
        languageManager.GetTextMateScopeByExtension(Arg.Any<string>()).Returns((string?)null);
        languageManager.GetTypeAssistance(Arg.Any<IEditor>()).Returns((ITypeAssistance?)null);

        ContainerLocator.SetContainer(new ServiceCollection()
            .AddSingleton(Substitute.For<ILogger>())
            .AddSingleton(Substitute.For<IFileIconService>())
            .AddSingleton(_settingsService)
            .AddSingleton(Substitute.For<IErrorService>())
            .AddSingleton(Substitute.For<IEditorHoverService>())
            .BuildServiceProvider());

        var logger = Substitute.For<ILogger>();
        var dockService = Substitute.For<IMainDockService>();
        var windowService = Substitute.For<IWindowService>();
        var paths = Substitute.For<IPaths>();
        paths.AppDataDirectory.Returns(Path.GetTempPath());

        _viewModel = new MarkdownEditViewModel(Path.Combine(Path.GetTempPath(), "test.md"), logger,
            Substitute.For<IFileIconService>(), _settingsService, dockService, languageManager, windowService,
            Substitute.For<IProjectExplorerService>(), Substitute.For<IErrorService>(),
            new BackupService(paths, dockService, _settingsService, logger, windowService,
                Substitute.For<IApplicationStateService>()));
        _viewModel.Editor.Document = new TextDocument(text);

        _view = new MarkdownEditView { DataContext = _viewModel };
        _window = new Window { Width = width, Height = 400, Content = _view };
        _window.Show();
        Layout();
    }

    private void Layout()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
            _window!.UpdateLayout();
        }
    }

    private void ScrollEditorTo(string lineText)
    {
        var editor = _viewModel.Editor;
        var line = editor.Document.Lines.First(x => editor.Document.GetText(x) == lineText);
        editor.ScrollToVerticalOffset(editor.TextArea.TextView.GetVisualTopByDocumentLine(line.LineNumber));
        Layout();
    }

    private void Wheel(Control control, double delta)
    {
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), _window!);
        _window!.MouseWheel(center!.Value, new Vector(0, delta));
        Layout();
    }

    private void AssertHeadingOnTop(string text)
    {
        Assert.InRange(GetTop(GetHeadings().Single(x => x.Text == text)), -2, 2);
    }

    private double GetTop(Control control)
    {
        // The block, which includes the margin of the text
        return ((Control)control.GetVisualParent()!).TranslatePoint(default, GetPreviewScrollViewer())!.Value.Y;
    }

    private CTextBlock[] GetHeadings()
    {
        return GetPreviewScrollViewer().GetVisualDescendants().OfType<CTextBlock>()
            .Where(x => x.Classes.Contains("Heading2")).ToArray();
    }

    private ScrollViewer GetPreviewScrollViewer()
    {
        return _view.FindControl<Control>("Preview")!.GetVisualDescendants().OfType<ScrollViewer>().First();
    }

    private async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
        Layout();
    }
}
