using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OneWare.Vcd.Parser;
using OneWare.Vcd.Parser.Data;
using OneWare.WaveFormViewer.Enums;
using OneWare.WaveFormViewer.Models;
using OneWare.WaveFormViewer.ViewModels;
using OneWare.WaveFormViewer.Views;
using Xunit;

namespace OneWare.WaveFormViewer.Tests;

/// <summary>
///     Tests records and arrays with a GHW file of GHDL.
/// </summary>
public class ObjectViewTests
{
    private static async Task<WaveFormViewModel> CreateAsync(params string[] names)
    {
        var reader = WaveformReader.Open(Path.Combine(AppContext.BaseDirectory, "Assets", "types.ghw"));
        var file = reader.ReadDefinition();
        await reader.ReadSignalsAsync(null, 1, false, CancellationToken.None);

        var viewModel = new WaveFormViewModel { Max = file.Definition.GetLastChangeTime()!.Value };
        var signals = file.Definition.Scopes.First(x => x.Name == "types_tb").Signals;
        foreach (var name in names) viewModel.AddSignal(signals.First(x => x.Name == name));
        viewModel.MarkerOffset = 5_000_000;
        return viewModel;
    }

    private static string[] GetRows(WaveFormViewModel viewModel)
    {
        return viewModel.Signals.Select(x => new string(' ', x.Level) + x.DisplayName).ToArray();
    }

    [AvaloniaFact]
    public async Task MarkerValue_ShowsAllElements()
    {
        var viewModel = await CreateAsync("rec", "mem", "recs", "t");

        Assert.Equal("(valid: 1, data: 3, cnt: -1000)", viewModel.Signals[0].MarkerValue);
        Assert.Equal("(0, 1, 0)", viewModel.Signals[1].MarkerValue);
        Assert.StartsWith("((valid: H, data: XXX, cnt: 1), (valid: U, ", viewModel.Signals[2].MarkerValue);
        Assert.Equal("1 us", viewModel.Signals[3].MarkerValue);

        viewModel.Signals[0].DataType = WaveDataType.Binary;
        Assert.StartsWith("(valid: 1, data: 0000011, cnt: 1111", viewModel.Signals[0].MarkerValue);
    }

    [AvaloniaFact]
    public async Task ToggleExpanded_ShowsElementsBelowTheRow()
    {
        var viewModel = await CreateAsync("clk", "recs", "state");

        viewModel.ToggleExpanded(viewModel.Signals[1]);
        viewModel.ToggleExpanded(viewModel.Signals[2]);
        string[] expanded =
            ["clk", "recs", " (1)", "  valid", "  data[6:0]", "  cnt", " (0)", "state"];
        Assert.Equal(expanded, GetRows(viewModel));
        Assert.Equal("H", viewModel.Signals[3].MarkerValue);
        Assert.Equal(["clk", "recs", "state"], viewModel.RootSignals.Select(x => x.DisplayName));

        // Expanded elements are still expanded when the row is opened again
        viewModel.ToggleExpanded(viewModel.Signals[1]);
        Assert.Equal(["clk", "recs", "state"], GetRows(viewModel));
        viewModel.ToggleExpanded(viewModel.Signals[1]);
        Assert.Equal(expanded, GetRows(viewModel));

        viewModel.Signals[1].DataType = WaveDataType.Hex;
        Assert.Equal(WaveDataType.Hex, viewModel.Signals[4].DataType);
    }

    [AvaloniaFact]
    public async Task MoveAndRemove_KeepElementsTogether()
    {
        var viewModel = await CreateAsync("clk", "rec", "mem", "state");
        viewModel.ToggleExpanded(viewModel.Signals[1]);
        viewModel.ToggleExpanded(viewModel.Signals[5]);
        string[] rec = ["rec", " valid", " data[6:0]", " cnt"];
        string[] mem = ["mem", " (0)", " (1)", " (2)"];
        Assert.Equal(["clk", ..rec, ..mem, "state"], GetRows(viewModel));

        // Down, dropped on an element
        viewModel.MoveSignal(viewModel.Signals[1], viewModel.Signals[6]);
        Assert.Equal(["clk", ..mem, ..rec, "state"], GetRows(viewModel));

        // Up
        viewModel.MoveSignal(viewModel.Signals[5], viewModel.Signals[0]);
        Assert.Equal([..rec, "clk", ..mem, "state"], GetRows(viewModel));

        // A row can not be moved into itself
        viewModel.MoveSignal(viewModel.Signals[0], viewModel.Signals[2]);
        viewModel.RemoveSignal(viewModel.Signals[1]);
        Assert.Equal([..rec, "clk", ..mem, "state"], GetRows(viewModel));

        viewModel.RemoveSignal(viewModel.Signals[0]);
        Assert.Equal(["clk", ..mem, "state"], GetRows(viewModel));
    }

    [AvaloniaFact]
    public async Task ObjectView_ShowsRecordAsTree()
    {
        var viewModel = await CreateAsync("clk", "recs", "rec");
        var view = viewModel.ObjectView;

        viewModel.IsObjectViewVisible = true;
        Assert.Equal("recs", view.Model?.DisplayName);
        Assert.False(view.IsTable);
        view.ToggleExpanded(view.Rows[0]);
        Assert.Equal(["(1)", "valid", "data[6:0]", "cnt", "(0)"], view.Rows.Select(x => x.Label));

        viewModel.SelectedSignal = viewModel.Signals[2];
        Assert.Equal(["valid", "data[6:0]", "cnt"], view.Rows.Select(x => x.Label));
        Assert.Equal(["1", "3", "-1000"], view.Rows.Select(x => x.Value));
        Assert.All(view.Rows, x => Assert.True(x.IsChanged));

        // Other signals do not replace the record
        viewModel.SelectedSignal = viewModel.Signals[0];
        Assert.Equal("rec", view.Model?.DisplayName);

        viewModel.RemoveSignal(viewModel.Signals[2]);
        Assert.Equal("recs", view.Model?.DisplayName);
        viewModel.RemoveSignal(viewModel.Signals[1]);
        Assert.Null(view.Model);
        Assert.True(viewModel.CanShowObjectView);
        viewModel.IsObjectViewVisible = false;
        Assert.False(viewModel.CanShowObjectView);
    }

    [AvaloniaFact]
    public async Task ObjectView_ShowsMemoryAsTable()
    {
        var viewModel = await CreateAsync("mem");
        viewModel.ShowInObjectView(viewModel.Signals[0]);

        var view = viewModel.ObjectView;
        Assert.True(view.IsTable);
        var row = Assert.Single(view.TableRows);
        Assert.Equal(["0", "1", "0"], row.Cells.Select(x => x.Value));
        Assert.Equal([false, true, false], row.Cells.Select(x => x.IsChanged));

        viewModel.MarkerOffset = 10_000_000;
        Assert.Equal(["0", "1", "2"], row.Cells.Select(x => x.Value));
        Assert.Equal([false, false, true], row.Cells.Select(x => x.IsChanged));
    }

    [AvaloniaTheory]
    [InlineData("rec")]
    [InlineData("mem")]
    public async Task View_ShowsRowsAndObjectView(string selected)
    {
        var viewModel = await CreateAsync("clk", "state", "rec", "mem", "t", "recs");
        viewModel.TimeScale = 1;
        var view = new WaveFormView { DataContext = viewModel };
        var window = new Window { Content = view, Width = 1100, Height = 520 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var names = view.GetControl<ListBox>("TextPartScroll");
        var button = names.ContainerFromIndex(2)!.GetVisualDescendants().OfType<Button>().Single();
        var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Assert.Equal(9, viewModel.Signals.Count);

        var waveWidth = view.GetControl<ListBox>("SimPartScroll").Bounds.Width;
        viewModel.ShowInObjectView(viewModel.Signals.First(x => x.DisplayName == selected));
        Dispatcher.UIThread.RunJobs();
        view.UpdateLayout();
        Assert.True(view.GetControl<ListBox>("SimPartScroll").Bounds.Width < waveWidth);

        var texts = view.GetVisualDescendants().OfType<ObjectView>().Single().GetVisualDescendants()
            .OfType<TextBlock>().Where(x => x.IsEffectivelyVisible).Select(x => x.Text).ToArray();
        Assert.Contains(selected, texts);
        Assert.Contains(selected == "rec" ? "-1000" : "(0)", texts);

        if (Environment.GetEnvironmentVariable("WAVEFORM_EXPORT_SAMPLE") is { } samplePath)
        {
            using var image = new RenderTargetBitmap(new PixelSize(1100, 520));
            image.Render(view);
            image.Save($"{samplePath}-{selected}.png", PngBitmapEncoderOptions.Default);
        }

        viewModel.IsObjectViewVisible = false;
        Dispatcher.UIThread.RunJobs();
        view.UpdateLayout();
        Assert.Equal(waveWidth, view.GetControl<ListBox>("SimPartScroll").Bounds.Width);
        window.Close();
    }
}
