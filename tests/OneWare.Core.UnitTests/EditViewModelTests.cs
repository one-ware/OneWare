using System.Reactive.Linq;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using OneWare.Core.Services;
using OneWare.Core.ViewModels.DockViews;
using OneWare.Essentials.Enums;
using OneWare.Essentials.Services;
using Xunit;

namespace OneWare.Core.UnitTests;

public sealed class EditViewModelTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "OneWare.Editor.Tests", Guid.NewGuid().ToString("N"));

    private readonly ILanguageManager _languageManager = Substitute.For<ILanguageManager>();
    private readonly ISettingsService _settingsService = Substitute.For<ISettingsService>();
    private readonly IWindowService _windowService = Substitute.For<IWindowService>();
    private readonly string _path;

    public EditViewModelTests()
    {
        Directory.CreateDirectory(_directory);
        _path = Path.Combine(_directory, "file.txt");
        _settingsService.GetSettingValue<double>("TypeAssistance_DisableLargeFile_Min").Returns(1000);
        _settingsService.GetSettingObservable<int>("Editor_IndentationSize").Returns(Observable.Return(4));
        _languageManager.GetTextMateScopeByExtension(Arg.Any<string>()).Returns((string?)null);
        _languageManager.GetTypeAssistance(Arg.Any<OneWare.Essentials.ViewModels.IEditor>())
            .Returns((OneWare.Essentials.LanguageService.ITypeAssistance?)null);

        ContainerLocator.SetContainer(new ServiceCollection()
            .AddSingleton(Substitute.For<ILogger>())
            .AddSingleton(Substitute.For<IFileIconService>())
            .BuildServiceProvider());
    }

    public void Dispose()
    {
        Directory.Delete(_directory, true);
    }

    [AvaloniaFact]
    public async Task KeepsEncodingOnSave()
    {
        var editor = await OpenAsync([0x61, 0xFC, 0x0D, 0x0A]);

        editor.CurrentDocument.Insert(0, "b");
        Assert.True(editor.IsDirty);
        Assert.True(await editor.SaveAsync());

        Assert.False(editor.IsDirty);
        Assert.Equal(new byte[] { 0x62, 0x61, 0xFC, 0x0D, 0x0A }, File.ReadAllBytes(_path));
    }

    [AvaloniaFact]
    public async Task LargeFilesBecomeDirty()
    {
        var editor = await OpenAsync(Encoding.UTF8.GetBytes(new string('a', 2000)));

        editor.CurrentDocument.Insert(0, "b");

        Assert.True(editor.DisableEditViewEvents);
        Assert.True(editor.IsDirty);
    }

    [AvaloniaFact]
    public async Task DoesNotSaveFileThatIsNotLoadedYet()
    {
        File.WriteAllText(_path, "content");
        var editor = Create();
        editor.InitializeContent();

        await editor.SaveAsync();
        await WaitAsync(() => !editor.IsLoading);

        Assert.Equal("content", File.ReadAllText(_path));
        Assert.Equal("content", editor.CurrentDocument.Text);
    }

    [AvaloniaFact]
    public async Task UnsavedChangesSurviveReinitialization()
    {
        var editor = await OpenAsync("one"u8.ToArray());
        editor.CurrentDocument.Insert(0, "my ");

        editor.InitializeContent();
        await Task.Delay(100);

        Assert.Equal("my one", editor.CurrentDocument.Text);
        Assert.True(editor.IsDirty);

        // The changes are still tracked
        await editor.SaveAsync();
        editor.CurrentDocument.Insert(0, "x");
        Assert.True(editor.IsDirty);
    }

    [AvaloniaTheory]
    [InlineData(MessageBoxStatus.Yes, "external", false)]
    [InlineData(MessageBoxStatus.No, "my one", true)]
    public async Task AsksBeforeUnsavedChangesAreReplaced(MessageBoxStatus answer, string expected, bool isDirty)
    {
        _windowService.ShowYesNoAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<MessageBoxIcon>(),
            Arg.Any<Window?>()).Returns(answer);
        var editor = await OpenAsync("one"u8.ToArray());
        editor.CurrentDocument.Insert(0, "my ");
        ChangeOnDisk("external");

        editor.InitializeContent();
        await WaitAsync(() => editor.IsDirty == isDirty && editor.CurrentDocument.Text == expected);

        await _windowService.Received(1).ShowYesNoAsync(Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<MessageBoxIcon>(), Arg.Any<Window?>());
        Assert.Equal(expected, editor.CurrentDocument.Text);
        Assert.Equal(isDirty, editor.IsDirty);
    }

    [AvaloniaFact]
    public async Task ReloadsUnchangedFileWithoutAsking()
    {
        var editor = await OpenAsync("one"u8.ToArray());
        ChangeOnDisk("external");

        editor.InitializeContent();
        await WaitAsync(() => editor.CurrentDocument.Text == "external");

        Assert.Equal("external", editor.CurrentDocument.Text);
        Assert.False(editor.IsDirty);
        await _windowService.DidNotReceive().ShowYesNoAsync(Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<MessageBoxIcon>(), Arg.Any<Window?>());
    }

    [Theory]
    [InlineData("a")]
    [InlineData("a_project_with_a_name_that_is_longer_than_forty_characters.fpgaproj")]
    public void RecentProjectsSupportLongNames(string name)
    {
        Assert.NotEmpty(new RecentFileViewModel(Path.Combine(_directory, name)).ShortenPath);
    }

    private void ChangeOnDisk(string text)
    {
        File.WriteAllText(_path, text);
        File.SetLastWriteTime(_path, DateTime.Now.AddSeconds(5));
    }

    private async Task<EditViewModel> OpenAsync(byte[] content)
    {
        File.WriteAllBytes(_path, content);
        var editor = Create();
        editor.InitializeContent();
        await WaitAsync(() => !editor.IsLoading);
        Assert.False(editor.LoadingFailed);
        // The document is observed right after loading
        await Task.Delay(50);
        return editor;
    }

    private EditViewModel Create()
    {
        var logger = Substitute.For<ILogger>();
        var dockService = Substitute.For<IMainDockService>();
        var paths = Substitute.For<IPaths>();
        paths.AppDataDirectory.Returns(_directory);

        return new EditViewModel(_path, logger, Substitute.For<IFileIconService>(), _settingsService, dockService,
            _languageManager, _windowService, Substitute.For<IProjectExplorerService>(),
            Substitute.For<IErrorService>(), new BackupService(paths, dockService, _settingsService, logger,
                _windowService, Substitute.For<IApplicationStateService>()));
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
    }
}
