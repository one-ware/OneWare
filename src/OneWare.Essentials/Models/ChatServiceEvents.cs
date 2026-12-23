using System.Windows.Input;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;

namespace OneWare.Essentials.Models;

public abstract class ChatEvent()
{
    /// <summary>
    /// Id of the sub-agent this event belongs to, or <c>null</c> when it comes from the main agent.
    /// The chat UI shows events of a sub-agent inside the corresponding
    /// <see cref="ChatSubAgentStartedEvent"/> block instead of the main conversation flow.
    /// </summary>
    public string? AgentId { get; init; }
}

public sealed class ChatMessageDeltaEvent(string content, string? messageId = null)
    : ChatEvent()
{
    public string Content { get; } = content;
    
    public string? MessageId { get; } = messageId;
}

public sealed class ChatMessageEvent(string content, string? messageId = null)
    : ChatEvent()
{
    public string Content { get; } = content;
    
    public string? MessageId { get; } = messageId;

    /// <summary>Display name of the model that produced this message, when the service reports it.</summary>
    public string? Model { get; init; }
}

public sealed class ChatReasoningDeltaEvent(string content, string? reasoningId = null)
    : ChatEvent()
{
    public string Content { get; } = content;
    
    public string? ReasoningId { get; } = reasoningId;
}

public sealed class ChatReasoningEvent(string content, string? reasoningId = null)
    : ChatEvent()
{
    public string Content { get; } = content;
    
    public string? ReasoningId { get; } = reasoningId;
}

public sealed class ChatUserMessageEvent(string content)
    : ChatEvent()
{
    public string Content { get; } = content;
}

/// <summary>
/// A message another chat session sent to this one (for example a Copilot chat asking a second chat for its
/// results). It is not written by the user and carries no approval; the agent usually starts a turn to handle it.
/// </summary>
public sealed class ChatPeerMessageEvent(string senderName, string? senderSessionId, string content)
    : ChatEvent()
{
    /// <summary>Display name of the sending session.</summary>
    public string SenderName { get; } = senderName;

    /// <summary>Id of the sending session, when the service reports it.</summary>
    public string? SenderSessionId { get; } = senderSessionId;

    public string Content { get; } = content;
}

public sealed class ChatToolExecutionStartEvent(string tool, string? toolCallId = null, bool isClientTool = false)
    : ChatEvent()
{
    public string Tool { get; } = tool;

    /// <summary>Id of the tool call, used to correlate with <see cref="ChatToolExecutionCompleteEvent"/>.</summary>
    public string? ToolCallId { get; } = toolCallId;

    /// <summary>
    /// True when the tool is executed by OneWare itself. Those tool calls are already reported
    /// through the AI function provider, so the chat UI only uses this event to attribute them to a
    /// sub-agent instead of rendering a second entry.
    /// </summary>
    public bool IsClientTool { get; } = isClientTool;

    /// <summary>Short description of what the tool was called with, when known.</summary>
    public string? Detail { get; init; }
}

/// <summary>
/// Completion of a tool call previously announced by <see cref="ChatToolExecutionStartEvent"/>.
/// </summary>
public sealed class ChatToolExecutionCompleteEvent(string toolCallId, bool success, string? output = null)
    : ChatEvent()
{
    public string ToolCallId { get; } = toolCallId;

    public bool Success { get; } = success;

    public string? Output { get; } = output;
}

/// <summary>
/// Raised when the agent delegated work to a sub-agent. The chat UI opens a collapsible block for
/// it; all following events carrying this <see cref="Id"/> as their <see cref="ChatEvent.AgentId"/>
/// belong inside that block.
/// </summary>
public sealed class ChatSubAgentStartedEvent(string id, string displayName)
    : ChatEvent()
{
    public string Id { get; } = id;

    public string DisplayName { get; } = displayName;

    /// <summary>What the sub-agent was created for, when the agent definition provides it.</summary>
    public string? Description { get; init; }

    /// <summary>The instructions (prompt) the spawning agent handed to the sub-agent, when known.</summary>
    public string? Instructions { get; init; }

    /// <summary>Model the sub-agent runs with, when known.</summary>
    public string? Model { get; init; }

    /// <summary>True when the sub-agent runs in the background instead of blocking its parent.</summary>
    public bool IsBackground { get; init; }

    /// <summary>Id of the spawning sub-agent, for nested delegation. Null when the main agent spawned it.</summary>
    public string? ParentSubAgentId { get; init; }
}

/// <summary>
/// Raised when a sub-agent announced by <see cref="ChatSubAgentStartedEvent"/> finished, failed or
/// was cancelled.
/// </summary>
public sealed class ChatSubAgentCompletedEvent(string id, bool success)
    : ChatEvent()
{
    public string Id { get; } = id;

    public bool Success { get; } = success;

    /// <summary>Error message when the sub-agent failed.</summary>
    public string? Error { get; init; }

    /// <summary>True when the sub-agent was torn down instead of finishing its work.</summary>
    public bool Cancelled { get; init; }

    public TimeSpan? Duration { get; init; }

    public long? TotalTokens { get; init; }

    public long? TotalToolCalls { get; init; }
}

/// <summary>
/// Raised when the AI loaded a skill into its context.
/// </summary>
public sealed class ChatSkillLoadedEvent(string skillName, string content)
    : ChatEvent()
{
    public string SkillName { get; } = skillName;

    /// <summary>The skill instructions the AI received.</summary>
    public string Content { get; } = content;
}

/// <summary>
/// An image the AI received from a tool (for example a screenshot of an MCP server or an image file it read).
/// The chat UI shows it below the tool call and keeps it in the chat history.
/// </summary>
public sealed class ChatImageEvent(byte[] data, string mimeType)
    : ChatEvent()
{
    /// <summary>Encoded image bytes (PNG, JPEG, GIF, WebP, …).</summary>
    public byte[] Data { get; } = data;

    public string MimeType { get; } = mimeType;

    /// <summary>Short description of the image, when the tool provides one.</summary>
    public string? Description { get; init; }

    /// <summary>Id of the tool call that returned the image, when known.</summary>
    public string? ToolCallId { get; init; }

    /// <summary>Name of the tool that returned the image, when known.</summary>
    public string? ToolName { get; init; }
}

public sealed class ChatErrorEvent(string message)
    : ChatEvent()
{
    public string? Message { get; } = message;
}

public sealed class ChatButtonEvent(string message, string buttonText, IRelayCommand<Control?> command)
    : ChatEvent()
{
    public string? Message { get; } = message;
    
    public string ButtonText { get; } = buttonText;

    public IRelayCommand<Control?> OnClickCommand { get; init; } = command;
}

public sealed class ChatPermissionRequestEvent(
    string message,
    string allowButtonText,
    string denyButtonText,
    IRelayCommand<Control?> allowCommand,
    IRelayCommand<Control?> denyCommand,
    string? allowForSessionButtonText = null,
    IRelayCommand<Control?>? allowForSessionCommand = null)
    : ChatEvent()
{
    public string Message { get; } = message;

    public string AllowButtonText { get; } = allowButtonText;

    public string DenyButtonText { get; } = denyButtonText;

    public IRelayCommand<Control?> AllowCommand { get; } = allowCommand;

    public IRelayCommand<Control?> DenyCommand { get; } = denyCommand;

    public string? AllowForSessionButtonText { get; } = allowForSessionButtonText;

    public IRelayCommand<Control?>? AllowForSessionCommand { get; } = allowForSessionCommand;
}

/// <summary>
/// The agent finished planning and asks how to continue: start the implementation, or keep
/// refining the plan.
/// </summary>
public sealed class ChatPlanReadyEvent(
    string summary,
    string? planContent,
    IRelayCommand<Control?> startImplementationCommand,
    IRelayCommand<Control?> updatePlanCommand)
    : ChatEvent()
{
    /// <summary>Short summary of the plan or of the proposed next step.</summary>
    public string Summary { get; } = summary;

    /// <summary>Full plan text, when the agent provided one.</summary>
    public string? PlanContent { get; } = planContent;

    /// <summary>Accepts the plan and lets the agent carry it out.</summary>
    public IRelayCommand<Control?> StartImplementationCommand { get; } = startImplementationCommand;

    /// <summary>Keeps planning so the user can have the plan changed.</summary>
    public IRelayCommand<Control?> UpdatePlanCommand { get; } = updatePlanCommand;

    public string StartImplementationButtonText { get; init; } = "Start implementation";

    public string UpdatePlanButtonText { get; init; } = "Update plan";

    /// <summary>
    /// Raised when the decision can no longer be made, e.g. because the turn was aborted. The UI
    /// stops offering the choice.
    /// </summary>
    public event EventHandler? Expired;

    /// <summary>Withdraws the offer; the commands must not be executed afterwards.</summary>
    public void Expire()
    {
        IsExpired = true;
        Expired?.Invoke(this, EventArgs.Empty);
    }

    public bool IsExpired { get; private set; }
}

public sealed class ChatIdleEvent()
    : ChatEvent()
{
    /// <summary>
    /// Display name of the model that produced the last response of the turn, when the service
    /// reports it. Lets the chat show which AI finished the turn even when the final message
    /// carried no model information.
    /// </summary>
    public string? Model { get; init; }
}

/// <summary>
/// Emitted when the agent asks the user a question mid-turn (free-form and/or multiple choice).
/// The chat UI must show an interactive prompt and invoke <see cref="SubmitCommand"/> with the
/// user's answer; the service blocks the agent callback until then.
/// </summary>
public sealed class ChatUserInputRequestEvent(
    string question,
    IReadOnlyList<string> choices,
    bool allowFreeform,
    IRelayCommand<string?> submitCommand)
    : ChatEvent()
{
    public string Question { get; } = question;

    public IReadOnlyList<string> Choices { get; } = choices;

    public bool AllowFreeform { get; } = allowFreeform;

    /// <summary>Invoked with the chosen or typed answer string.</summary>
    public IRelayCommand<string?> SubmitCommand { get; } = submitCommand;
}

/// <summary>
/// Signals the chat UI to clear all current messages and start fresh.
/// Emitted when the service initiates a new session autonomously (e.g. a remote session),
/// without going through the normal <see cref="IChatService.NewChatAsync"/> path.
/// </summary>
public sealed class ChatClearMessagesEvent() : ChatEvent()
{
}

/// <summary>
/// Asks the chat UI to write <see cref="Text"/> into the input box without sending it.
/// Raised by <see cref="IChatService.PrepareMessage"/>.
/// </summary>
public sealed class ChatPrepareMessageEvent(string text, bool replaceExisting = false) : ChatEvent()
{
    public string Text { get; } = text;

    /// <summary>Whether the text replaces what is already in the input instead of being added below it.</summary>
    public bool ReplaceExisting { get; } = replaceExisting;
}

public sealed class StatusEvent(bool isConnected, string statusText)
{
    public bool IsConnected { get; } = isConnected;
    public string StatusText { get; } = statusText;
}
