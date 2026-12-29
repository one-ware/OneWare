using System.Reactive.Subjects;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using OneWare.Essentials.Services;
using OneWare.Vcd.Parser.Data;
using OneWare.Vcd.Viewer.Models;
using OneWare.Vcd.Viewer.ViewModels;
using Xunit;

namespace OneWare.WaveFormViewer.Tests;

public sealed class VcdViewModelTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory().FullName;

    public VcdViewModelTests()
    {
        ContainerLocator.SetContainer(new ServiceCollection()
            .AddSingleton(Substitute.For<ILogger>())
            .AddSingleton(Substitute.For<IFileIconService>())
            .BuildServiceProvider());
    }

    public void Dispose()
    {
        Directory.Delete(_directory, true);
    }

    private async Task<VcdViewModel> OpenAsync(string assetName, int? length = null)
    {
        var content = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Assets", assetName));
        var path = Path.Combine(_directory, assetName);
        await File.WriteAllBytesAsync(path, content[..(length ?? content.Length)]);

        var settings = Substitute.For<ISettingsService>();
        settings.GetSettingObservable<int>("VcdViewer_LoadingThreads").Returns(new BehaviorSubject<int>(2));
        settings.GetComboOptions<int>("VcdViewer_LoadingThreads").Returns([1, 2]);
        settings.GetSettingValue<bool>("VcdViewer_SaveView_Enable").Returns(true);

        var viewModel = new VcdViewModel(path, Substitute.For<IProjectExplorerService>(),
            Substitute.For<IMainDockService>(), Substitute.For<IFileIconService>(), settings,
            Substitute.For<IWindowService>());
        viewModel.InitializeContent();
        await viewModel.DefinitionLoaded;
        return viewModel;
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }

    private static IVcdSignal FindSignal(IEnumerable<VcdScopeModel> scopes, string name)
    {
        return Flatten(scopes).SelectMany(x => x.Signals).First(x => x.Name == name);

        static IEnumerable<VcdScopeModel> Flatten(IEnumerable<VcdScopeModel> scopes)
        {
            return scopes.SelectMany(x => Flatten(x.Scopes).Prepend(x));
        }
    }

    [AvaloniaTheory]
    [InlineData("types.vcd", "types_tb")]
    [InlineData("types.ghw", "types_tb")]
    [InlineData("types.fst", "types")] // Has no scope for the top level
    public async Task Open_ShowsScopesAndValues(string assetName, string topScope)
    {
        var viewModel = await OpenAsync(assetName);
        Assert.Equal(topScope, viewModel.Scopes[0].Name);

        // Can be added while the file is loading
        var signal = FindSignal(viewModel.Scopes, "bv[0:4]");
        viewModel.AddSignal(signal);
        await WaitAsync(() => !viewModel.IsLoading);

        Assert.False(viewModel.LoadingFailed);
        Assert.Equal(200000000, viewModel.WaveFormViewer.Max);
        Assert.Equal(long.MaxValue, viewModel.WaveFormViewer.LoadingMarkerOffset);
        Assert.Equal(5000000, signal.GetChangeTimeFromIndex(1));

        var ok = FindSignal(viewModel.Scopes, "ok");
        viewModel.AddSignal(ok);
        await WaitAsync(() => ok.GetChangeTimeFromIndex(1) == 5000000);
    }

    [AvaloniaFact]
    public async Task Open_LoadsValuesOfSavedSignals()
    {
        var first = await OpenAsync("types.fst");
        await WaitAsync(() => !first.IsLoading);
        first.AddSignal(FindSignal(first.Scopes, "state"));
        Assert.True(await first.SaveAsync());

        var second = await OpenAsync("types.fst");
        await WaitAsync(() => !second.IsLoading);

        var signal = Assert.Single(second.WaveFormViewer.Signals).Signal;
        Assert.Equal("state", signal.Name);
        Assert.Equal("run", signal.GetValueFromOffset(5000000));
        Assert.False(second.IsDirty);
    }

    [AvaloniaFact]
    public async Task Open_KeepsExpandedRecordsOfTheSavedView()
    {
        var first = await OpenAsync("types.ghw");
        await WaitAsync(() => !first.IsLoading);
        first.AddSignal(FindSignal(first.Scopes, "rec"));
        first.WaveFormViewer.ToggleExpanded(first.WaveFormViewer.Signals[0]);
        Assert.True(await first.SaveAsync());

        var second = await OpenAsync("types.ghw");
        await WaitAsync(() => !second.IsLoading);

        Assert.Equal(["rec", "valid", "data[6:0]", "cnt"], second.WaveFormViewer.Signals.Select(x => x.DisplayName));
        Assert.False(second.IsDirty);
    }

    [AvaloniaTheory]
    [InlineData("types.ghw")]
    [InlineData("types.fst")]
    public async Task Open_FileThatIsStillWritten_IsLoadedWhenItIsComplete(string assetName)
    {
        var viewModel = await OpenAsync(assetName, 700);
        var content = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Assets", assetName));
        await File.WriteAllBytesAsync(Path.Combine(_directory, assetName), content);

        await WaitAsync(() => !viewModel.IsLoading);
        Assert.False(viewModel.LoadingFailed);
        Assert.Equal(200000000, viewModel.WaveFormViewer.Max);
    }

    [AvaloniaFact]
    public async Task Open_DamagedFile_ShowsValuesBeforeTheDamage()
    {
        var viewModel = await OpenAsync("types.ghw", 5000);
        await WaitAsync(() => !viewModel.IsLoading);

        Assert.True(viewModel.LoadingFailed);
        Assert.InRange(viewModel.WaveFormViewer.Max, 1, 199999999);
    }
}
