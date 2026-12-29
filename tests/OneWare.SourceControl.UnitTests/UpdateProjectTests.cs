using System.Reactive.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Headless.XUnit;
using LibGit2Sharp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using OneWare.Essentials.Enums;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;
using OneWare.SourceControl.ViewModels;
using OneWare.SourceControl.Views;
using Xunit;

namespace OneWare.SourceControl.UnitTests;

/// <summary>The button next to the branch, with a clone that is one commit behind its remote.</summary>
public sealed class UpdateProjectTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "OneWare.Git.Tests", Guid.NewGuid().ToString("N"));

    private readonly Signature _signature = new("Git Tests", "git-tests@example.invalid", DateTimeOffset.Now);
    private readonly IWindowService _windowService = Substitute.For<IWindowService>();
    private readonly string _clone;
    private SourceControlViewModel? _viewModel;
    private Window? _window;

    public UpdateProjectTests()
    {
        var remote = Path.Combine(_directory, "remote.git");
        var other = Path.Combine(_directory, "other");
        _clone = Path.Combine(_directory, "clone");

        Repository.Init(remote, true);
        Repository.Init(other);
        using var repository = new Repository(other);
        repository.Refs.UpdateTarget("HEAD", "refs/heads/test-main");
        Commit(repository, "one\n");
        repository.Network.Remotes.Add("origin", remote);
        GitOperations.PublishBranch(repository, "origin", new PushOptions());

        Repository.Clone(remote, _clone, new CloneOptions { BranchName = "test-main" });
        using (var clone = new Repository(_clone))
        {
            clone.Config.Set("user.name", _signature.Name);
            clone.Config.Set("user.email", _signature.Email);
            clone.Config.Set("core.autocrlf", false);
        }

        Commit(repository, "two\n");
        GitOperations.PushHead(repository, new PushOptions());
    }

    public void Dispose()
    {
        _window?.Close();
        _viewModel?.Dispose();
        foreach (var file in Directory.EnumerateFiles(_directory, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_directory, true);
    }

    [AvaloniaFact]
    public async Task PullsIncomingCommits()
    {
        var button = await OpenAsync();
        var count = button.FindControl<TextBlock>("IncomingCount")!;
        Assert.False(count.IsVisible);

        await _viewModel!.FetchAsyncCommand.ExecuteAsync(null);
        Assert.True(count.IsVisible);
        Assert.Equal("1", count.Text);

        var update = button.FindControl<Button>("UpdateButton")!;
        Assert.True(update.IsVisible);
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)update.Command!).ExecuteAsync(null);

        Assert.Equal("two\n", ReadFile());
        Assert.False(count.IsVisible);
    }

    [AvaloniaFact]
    public async Task KeepsLocalChangesAndExplainsWhatToDo()
    {
        await OpenAsync();
        File.WriteAllText(Path.Combine(_clone, "file.txt"), "mine\n");

        await _viewModel!.PullAsyncCommand.ExecuteAsync(null);

        Assert.Equal("mine\n", ReadFile());
        _windowService.Received(1).ShowNotification("Git", Arg.Is<string>(x => x.Contains("Commit or discard")),
            NotificationType.Warning);
    }

    [AvaloniaFact]
    public async Task IsHiddenWithoutUpstream()
    {
        using (var clone = new Repository(_clone))
            Commands.Checkout(clone, clone.CreateBranch("local"));

        var button = await OpenAsync();

        Assert.Equal("local", _viewModel!.ActiveRepository!.HeadBranch!.FriendlyName);
        Assert.False(button.FindControl<Button>("UpdateButton")!.IsVisible);
    }

    [AvaloniaFact]
    public async Task CommitsStagedChangesOrEverything()
    {
        await OpenAsync();
        Assert.True(_viewModel!.ActiveRepository!.IsClean);
        File.WriteAllText(Path.Combine(_clone, "file.txt"), "mine\n");
        File.WriteAllText(Path.Combine(_clone, "new.txt"), "new\n");
        await _viewModel.RefreshAsyncCommand.ExecuteAsync(null);
        Assert.False(_viewModel.ActiveRepository.IsClean);
        Assert.Equal("Commit All", _viewModel.CommitLabel);
        Assert.False(_viewModel.CanCommit);

        using (var clone = new Repository(_clone)) Commands.Stage(clone, "new.txt");
        await _viewModel.RefreshAsyncCommand.ExecuteAsync(null);
        Assert.Equal("Commit Staged", _viewModel.CommitLabel);
        _viewModel.CommitMessage = "only the new file";
        Assert.True(_viewModel.CanCommit);
        await _viewModel.CommitChangesAsyncCommand.ExecuteAsync(null);

        Assert.Equal("", _viewModel.CommitMessage);
        Assert.Equal("Commit All", _viewModel.CommitLabel);
        Assert.Equal("file.txt", Assert.Single(_viewModel.ActiveRepository.Changes).Name);
        Assert.Equal(1, _viewModel.ActiveRepository.PushCommits);
    }

    [AvaloniaFact]
    public async Task AmendAsksBeforeChangingAPushedCommit()
    {
        await OpenAsync();
        var head = _viewModel!.ActiveRepository!.HeadBranch!.Tip.Sha;

        _viewModel.IsAmend = true;
        Assert.Equal("one", _viewModel.CommitMessage);
        Assert.Equal("Amend Commit", _viewModel.CommitLabel);
        Assert.False(_viewModel.CommitAndPushAsyncCommand.CanExecute(null));
        _viewModel.CommitMessage = "changed";

        _windowService.ShowYesNoAsync(default!, default!, default, default).ReturnsForAnyArgs(MessageBoxStatus.No);
        await _viewModel.CommitChangesAsyncCommand.ExecuteAsync(null);
        Assert.Equal(head, _viewModel.ActiveRepository.HeadBranch!.Tip.Sha);
        Assert.True(_viewModel.IsAmend);

        _windowService.ShowYesNoAsync(default!, default!, default, default).ReturnsForAnyArgs(MessageBoxStatus.Yes);
        await _viewModel.CommitChangesAsyncCommand.ExecuteAsync(null);
        Assert.Equal("changed", _viewModel.ActiveRepository.HeadBranch!.Tip.MessageShort);
        Assert.False(_viewModel.IsAmend);
        Assert.Equal("", _viewModel.CommitMessage);
    }

    [AvaloniaFact]
    public async Task TurningAmendOffRemovesOnlyTheFilledInMessage()
    {
        await OpenAsync();
        _viewModel!.IsAmend = true;
        _viewModel.IsAmend = false;
        Assert.Equal("", _viewModel.CommitMessage);

        _viewModel.CommitMessage = "my text";
        _viewModel.IsAmend = true;
        _viewModel.IsAmend = false;
        Assert.Equal("my text", _viewModel.CommitMessage);
    }

    [AvaloniaFact]
    public async Task CommitAndPushSendsTheCommit()
    {
        using (var clone = new Repository(_clone)) Commands.Pull(clone, _signature, new PullOptions());
        await OpenAsync();
        File.WriteAllText(Path.Combine(_clone, "file.txt"), "three\n");
        await _viewModel!.RefreshAsyncCommand.ExecuteAsync(null);
        _viewModel.CommitMessage = "three";

        await _viewModel.CommitAndPushAsyncCommand.ExecuteAsync(null);

        Assert.Equal(0, _viewModel.ActiveRepository!.PushCommits);
        using var remote = new Repository(Path.Combine(_directory, "remote.git"));
        Assert.Equal("three", remote.Branches["test-main"].Tip.MessageShort);
    }

    [AvaloniaFact]
    public async Task ABranchAndItsRemoteShareABadge()
    {
        await OpenAsync();
        var badge = Assert.Single(_viewModel!.ActiveRepository!.History[0].Refs);
        Assert.Equal("test-main", badge.Name);
        Assert.Equal("origin/test-main", badge.RemoteName);

        await _viewModel.FetchAsyncCommand.ExecuteAsync(null);
        Assert.All(_viewModel.ActiveRepository.History.SelectMany(x => x.Refs), x => Assert.False(x.HasRemote));
    }

    private async Task<UpdateProjectButton> OpenAsync()
    {
        var settingsService = Substitute.For<ISettingsService>();
        settingsService.GetSettingObservable<double>(Arg.Any<string>()).Returns(Observable.Return(0.0));
        settingsService.GetSettingObservable<bool>(Arg.Any<string>()).Returns(Observable.Return(false));
        var logger = Substitute.For<ILogger>();
        ContainerLocator.SetContainer(new ServiceCollection()
            .AddSingleton(settingsService)
            .AddSingleton(logger)
            .BuildServiceProvider());

        var project = Substitute.For<IProjectRoot>();
        project.RootFolderPath.Returns(_clone);
        var projectExplorer = Substitute.For<IProjectExplorerService>();
        projectExplorer.Projects.Returns([project]);
        projectExplorer.ActiveProject.Returns(project);

        _viewModel = new SourceControlViewModel(logger, settingsService, Substitute.For<IApplicationStateService>(),
            Substitute.For<IFileIconService>(), Substitute.For<IMainDockService>(), _windowService,
            Substitute.For<IPaths>(), projectExplorer, Substitute.For<IApplicationCommandService>());
        await _viewModel.RefreshAsyncCommand.ExecuteAsync(null);

        var branchView = new SourceControlBranchView { DataContext = _viewModel };
        _window = new Window { Content = branchView, Width = 400, Height = 60 };
        _window.Show();
        return ((StackPanel)branchView.Content!).Children.OfType<UpdateProjectButton>().Single();
    }

    private void Commit(Repository repository, string content)
    {
        File.WriteAllText(Path.Combine(repository.Info.WorkingDirectory, "file.txt"), content);
        Commands.Stage(repository, "file.txt");
        repository.Commit(content.Trim(), _signature, _signature);
    }

    private string ReadFile()
    {
        return File.ReadAllText(Path.Combine(_clone, "file.txt"));
    }
}
