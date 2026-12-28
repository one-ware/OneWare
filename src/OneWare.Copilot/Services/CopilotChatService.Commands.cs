using System.Text.RegularExpressions;
using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using Microsoft.Extensions.Logging;
using OneWare.Essentials.Enums;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;

namespace OneWare.Copilot.Services;

// Slash commands ("/remote on", "/compact", skills): offered in the chat input and run by the Copilot runtime.
public abstract partial class CopilotChatServiceBase
{
    private const string RemoteCommandName = "remote";

    /// <summary>
    /// Runtime commands that change something OneWare has its own control for. Running them would leave that control
    /// (and for approvals, what the user believes is allowed) out of sync with the session.
    /// </summary>
    private static readonly Dictionary<string, string> CommandsWithOwnControl = new(StringComparer.OrdinalIgnoreCase)
    {
        ["allow-all"] = "Use the approval mode in the chat footer instead.",
        ["permissions"] = "Use the approval mode in the chat footer instead.",
        ["reset-allowed-tools"] = "Use the approval mode in the chat footer instead.",
        ["autopilot"] = "Use the interaction mode in the chat footer instead.",
        ["plan"] = "Select the Plan agent instead.",
        ["model"] = "Use the model selection instead.",
        ["cwd"] = "The chat works in the active project. Open another project to change it.",
        ["mcp"] = "Use the connectors in the settings instead.",
        ["sandbox"] = "OneWare runs commands in its own terminal, which the sandbox does not cover.",
        ["rename"] = "Rename the chat from its context menu in the chat overview instead."
    };

    /// <summary>Commands that need a GitHub account, which chats with another provider don't have.</summary>
    private static readonly HashSet<string> GitHubCommands =
        new(StringComparer.OrdinalIgnoreCase) { RemoteCommandName, "share" };

    public async Task<IReadOnlyList<ChatCommandInfo>> GetCommandsAsync(CancellationToken cancellationToken = default)
    {
        if (Client == null || SelectedModel == null) return [];

        try
        {
            // The commands depend on the session (its skills), and a chat has none before the first prompt.
            await EnsureSessionAsync().WaitAsync(cancellationToken);
            if (_session is not { } session) return [];

            var result = await session.Rpc.Commands.ListAsync(cancellationToken: cancellationToken);
            return BuildCommands(result.Commands ?? [], _byokConfiguration == null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            ContainerLocator.Container.Resolve<ILogger>().LogWarning(e, "Could not list Copilot commands.");
            return [];
        }
    }

    internal static IReadOnlyList<ChatCommandInfo> BuildCommands(IEnumerable<SlashCommandInfo> commands,
        bool hasGitHubAccount) =>
        commands
            .Where(x => !string.IsNullOrWhiteSpace(x.Name) &&
                        GetCommandBlockReason(x.Name, hasGitHubAccount) == null)
            .Select(x => new ChatCommandInfo(x.Name)
            {
                Description = x.Description,
                InputHint = x.Input?.Hint,
                Aliases = x.Aliases?.ToArray() ?? [],
                Choices = x.Input?.Choices?
                    .Select(choice => new ChatCommandChoice(choice.Name) { Description = choice.Description })
                    .ToArray() ?? []
            })
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Why OneWare does not run the runtime command, or <c>null</c> if it does.</summary>
    internal static string? GetCommandBlockReason(string name, bool hasGitHubAccount)
    {
        if (CommandsWithOwnControl.TryGetValue(name, out var reason)) return reason;
        return !hasGitHubAccount && GitHubCommands.Contains(name)
            ? "It is only available with GitHub Copilot as the provider."
            : null;
    }

    /// <summary>
    /// Splits <c>/name input</c>. Paths such as <c>/home/me/file</c> are no commands.
    /// </summary>
    internal static bool TryParseCommand(string prompt, out string name, out string input)
    {
        var match = Regex.Match(prompt.Trim(), @"^/([^\s/]+)(?:\s+(.*))?$", RegexOptions.Singleline);
        name = match.Groups[1].Value;
        input = match.Groups[2].Value;
        return match.Success;
    }

    /// <summary>
    /// Runs <paramref name="prompt"/> if it is a command the runtime knows. Returns <c>false</c> for everything
    /// else, which is then sent to the model as it is.
    /// </summary>
    private async Task<bool> TryRunCommandAsync(CopilotSession session, string prompt, ChatSendMode mode)
    {
        if (!TryParseCommand(prompt, out var name, out var input)) return false;

        SlashCommandInfo? command;
        try
        {
            var available = await session.Rpc.Commands.ListAsync().ConfigureAwait(false);
            command = available.Commands?.FirstOrDefault(x =>
                string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase) ||
                x.Aliases?.Contains(name, StringComparer.OrdinalIgnoreCase) == true);
        }
        catch (Exception e)
        {
            ContainerLocator.Container.Resolve<ILogger>().LogWarning(e, "Could not list Copilot commands.");
            return false;
        }

        if (command == null) return false;

        ChatEvent? output;
        if (GetCommandBlockReason(command.Name, _byokConfiguration == null) is { } reason)
        {
            output = new ChatErrorEvent($"/{command.Name} is not available in OneWare. {reason}");
        }
        else if (mode != ChatSendMode.Send && !command.AllowDuringAgentExecution)
        {
            output = new ChatErrorEvent($"/{command.Name} can only run while the agent is not working.");
        }
        else if (string.Equals(command.Name, RemoteCommandName, StringComparison.OrdinalIgnoreCase))
        {
            // Not through the runtime command: the chat shows whether the session is remote.
            output = await RunRemoteCommandAsync(input).ConfigureAwait(false);
        }
        else
        {
            try
            {
                var result = await session.Rpc.Commands.InvokeAsync(command.Name, input).ConfigureAwait(false);

                if (result is SlashCommandInvocationResultAgentPrompt agentPrompt)
                {
                    if (!string.IsNullOrWhiteSpace(agentPrompt.Notice))
                        RaiseEvent(CreateCommandMessage(agentPrompt.Notice));

                    // The timeline shows the command as the user typed it.
                    await SendPromptAsync(session, agentPrompt.Prompt, prompt, mode).ConfigureAwait(false);
                    return true;
                }

                output = DescribeCommandResult(command.Name, result);
            }
            catch (Exception e)
            {
                ContainerLocator.Container.Resolve<ILogger>().LogWarning(e, "Copilot command /{Command} failed.",
                    command.Name);
                output = new ChatErrorEvent(GetCommandError(e.Message));
            }
        }

        // No turn starts, so the runtime neither confirms the message nor reports that it is idle again.
        RaiseEvent(new ChatUserMessageEvent(prompt));
        if (output != null) RaiseEvent(output);
        if (mode == ChatSendMode.Send) RaiseEvent(new ChatIdleEvent());
        return true;
    }

    /// <summary><c>/remote</c> alone toggles.</summary>
    private async Task<ChatEvent?> RunRemoteCommandAsync(string input)
    {
        switch (input.Trim().ToLowerInvariant())
        {
            case "on":
            case "" when !IsRemoteSession:
                await EnableRemoteSessionAsync().ConfigureAwait(false);
                return null;
            case "off":
            case "":
                await DisableRemoteSessionAsync().ConfigureAwait(false);
                return null;
            case "show":
                return CreateCommandMessage(IsRemoteSession && RemoteSessionUrl is { } url
                    ? DescribeRemoteSession(url)
                    : "Remote control is disabled for this session.");
            default:
                return new ChatErrorEvent("Usage: /remote [on|off|show]");
        }
    }

    internal static ChatEvent DescribeCommandResult(string name, SlashCommandInvocationResult result)
    {
        switch (result)
        {
            case SlashCommandInvocationResultText text when !string.IsNullOrWhiteSpace(text.Text):
                return CreateCommandMessage(text.Markdown == true ? text.Text : FormatPlainText(text.Text));
            case SlashCommandInvocationResultCompleted { Message: { Length: > 0 } message }:
                return CreateCommandMessage(message);
            case SlashCommandInvocationResultSelectSubcommand select:
                return CreateCommandMessage($"{select.Title}\n\n" + string.Join("\n",
                    select.Options.Select(x => $"- `/{select.Command} {x.Name}` {x.Description}")));
            case SlashCommandInvocationResultAddTimelineEntry { Entry: { } entry }:
            {
                var content = string.IsNullOrWhiteSpace(entry.Url) ? entry.Text : $"{entry.Text}\n\n{CreateLink(entry.Url)}";
                return entry.Type == "error" ? new ChatErrorEvent(content) : CreateCommandMessage(content);
            }
            case SlashCommandInvocationResultText or SlashCommandInvocationResultCompleted:
                return CreateCommandMessage($"/{name} completed.");
            default:
                // Dialogs of the Copilot CLI
                return new ChatErrorEvent($"/{name} needs the Copilot CLI and is not available in OneWare.");
        }
    }

    internal static string DescribeRemoteSession(string url) => $"Remote session active: {CreateLink(url)}";

    // The chat only makes Markdown links clickable, not plain addresses
    private static string CreateLink(string url) => $"[{url}]({url})";

    // An own id, so the output never replaces an answer that is still streaming.
    private static ChatMessageEvent CreateCommandMessage(string content) => new(content, $"command-{Guid.NewGuid():N}");

    /// <summary>Keeps the line breaks and alignment of terminal output, which Markdown would drop.</summary>
    internal static string FormatPlainText(string text)
    {
        text = Regex.Replace(text, @"\x1B(?:\[[0-?]*[ -/]*[@-~]|\][^\x07\x1B]*(?:\x07|\x1B\\))", string.Empty).Trim();
        if (!text.Contains('\n')) return text;

        var fence = "```";
        while (text.Contains(fence)) fence += "`";
        return $"{fence}text\n{text}\n{fence}";
    }

    /// <summary>The message of the runtime without the SDK's description of the failed request.</summary>
    internal static string GetCommandError(string message)
    {
        const string marker = "failed with message: ";
        var index = message.IndexOf(marker, StringComparison.Ordinal);
        return index < 0 ? message : message[(index + marker.Length)..];
    }
}
