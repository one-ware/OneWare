using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using OneWare.Chat.Services;
using OneWare.Chat.ViewModels;
using OneWare.Chat.Views;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;
using Xunit;

namespace OneWare.Chat.UnitTests;

public sealed class ChatViewSuggestionTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("oneware-chat-").FullName;
    private readonly FakeChatService _service = new();
    private Window? _window;

    public void Dispose()
    {
        Directory.Delete(_directory, true);
    }

    [AvaloniaFact]
    public void CommandAndValueAreCompletedAndSent()
    {
        var (input, popup, list) = Show();

        _window!.KeyTextInput("/");
        Dispatcher.UIThread.RunJobs();
        Assert.True(popup.IsOpen);
        Assert.Equal(["/compact", "/remote [on|off]"], Items(list));

        _window.KeyTextInput("re");
        Assert.Equal(["/remote [on|off]"], Items(list));
        Assert.Equal(1, _service.CommandRequests); // filtered locally

        Press(Key.Tab, PhysicalKey.Tab);
        Assert.Equal("/remote ", input.Text);
        Assert.True(popup.IsOpen);
        Assert.Equal(["on", "off"], Items(list));

        Press(Key.Down, PhysicalKey.ArrowDown);
        Press(Key.Enter, PhysicalKey.Enter);
        Assert.Equal("/remote off ", input.Text);
        Assert.False(popup.IsOpen);
        Assert.Empty(_service.Sent);

        Press(Key.Enter, PhysicalKey.Enter);
        Assert.Equal(["/remote off"], _service.Sent);
    }

    [AvaloniaFact]
    public void EnterSendsACompletelyTypedCommand()
    {
        var (_, popup, _) = Show();

        _window!.KeyTextInput("/remote on");
        Dispatcher.UIThread.RunJobs();
        Assert.True(popup.IsOpen);

        Press(Key.Enter, PhysicalKey.Enter);
        Assert.Equal(["/remote on"], _service.Sent);
    }

    [AvaloniaFact]
    public void EscapeClosesTheListUntilTheNextPart()
    {
        var (_, popup, _) = Show();

        _window!.KeyTextInput("/");
        Dispatcher.UIThread.RunJobs();
        Press(Key.Escape, PhysicalKey.Escape);
        Assert.False(popup.IsOpen);

        _window.KeyTextInput("remote");
        Assert.False(popup.IsOpen);

        _window.KeyTextInput(" ");
        Assert.True(popup.IsOpen);
    }

    [AvaloniaFact]
    public void MentionsAreStillCompleted()
    {
        var (input, popup, _) = Show();

        _window!.KeyTextInput("ask @ua");
        Dispatcher.UIThread.RunJobs();
        Assert.True(popup.IsOpen);

        Press(Key.Enter, PhysicalKey.Enter);
        Assert.Equal("ask @UART driver ", input.Text);
        Assert.False(popup.IsOpen);
        Assert.Equal("1", Assert.Single(_service.Mentions).Id);
    }

    private static IEnumerable<string> Items(ListBox list) =>
        list.ItemsSource!.Cast<ChatInputSuggestion>().Select(x => x.DisplayName);

    private void Press(Key key, PhysicalKey physicalKey)
    {
        _window!.KeyPress(key, RawInputModifiers.None, physicalKey, null);
        Dispatcher.UIThread.RunJobs();
    }

    private (TextBox Input, Popup Popup, ListBox List) Show()
    {
        var paths = Stub.Create<IPaths>(new() { ["get_AppDataDirectory"] = _directory });
        var viewModel = new ChatViewModel(Stub.Create<IAiFunctionProvider>(), Stub.Create<IMainDockService>(),
            new AiFileEditService(Stub.Create<IMainDockService>(), Stub.Create<ISettingsService>()), paths, Stub.Create<ISettingsService>(),
            Stub.Create<IApplicationStateService>(), Stub.Create<IChatAgentService>(), Stub.Create<IWindowService>());
        viewModel.RegisterChatService(_service);
        viewModel.SelectedChatService = _service;
        viewModel.NewChatCommand.Execute(null);

        var view = new ChatView { DataContext = viewModel };
        _window = new Window { Width = 600, Height = 600, Content = view };
        _window.Show();
        Dispatcher.UIThread.RunJobs();
        _service.Connect();
        Dispatcher.UIThread.RunJobs();

        var input = view.FindControl<TextBox>("CommandBox")!;
        input.Focus();
        return (input, view.FindControl<Popup>("SuggestionPopup")!, view.FindControl<ListBox>("SuggestionList")!);
    }

    private sealed class FakeChatService : IChatServiceWithCommands, IChatServiceWithMentions
    {
        public List<string> Sent { get; } = [];
        public List<ChatMentionCandidate> Mentions { get; } = [];
        public int CommandRequests { get; private set; }

        public string Name => "Fake";
        public Control? BottomUiExtension => null;

        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler SessionReset { add { } remove { } }
        public event EventHandler<ChatEvent>? EventReceived { add { } remove { } }
        public event EventHandler<StatusEvent>? StatusChanged;

        public void Connect() => StatusChanged?.Invoke(this, new StatusEvent(true, "Connected"));

        public Task<bool> InitializeAsync()
        {
            Connect();
            return Task.FromResult(true);
        }

        public Task SendAsync(string prompt)
        {
            Sent.Add(prompt);
            return Task.CompletedTask;
        }

        public Task AbortAsync() => Task.CompletedTask;
        public Task NewChatAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public Task<IReadOnlyList<ChatCommandInfo>> GetCommandsAsync(CancellationToken cancellationToken = default)
        {
            CommandRequests++;
            return Task.FromResult<IReadOnlyList<ChatCommandInfo>>(
            [
                new ChatCommandInfo("compact"),
                new ChatCommandInfo("remote")
                {
                    InputHint = "[on|off]", Choices = [new ChatCommandChoice("on"), new ChatCommandChoice("off")]
                }
            ]);
        }

        public Task<IReadOnlyList<ChatMentionCandidate>> GetMentionCandidatesAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ChatMentionCandidate>>([new ChatMentionCandidate("1", "UART driver")]);

        public void AddMention(ChatMentionCandidate candidate) => Mentions.Add(candidate);
    }

    /// <summary>A service whose members do nothing and return defaults or the given values.</summary>
    public class Stub : DispatchProxy
    {
        private Dictionary<string, object?> _values = [];

        public static T Create<T>(Dictionary<string, object?>? values = null) where T : class
        {
            var proxy = Create<T, Stub>();
            ((Stub)(object)proxy)._values = values ?? [];
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (_values.TryGetValue(targetMethod!.Name, out var value)) return value;
            var type = targetMethod.ReturnType;
            if (type == typeof(Task)) return Task.CompletedTask;
            return type.IsValueType && type != typeof(void) ? Activator.CreateInstance(type) : null;
        }
    }
}
