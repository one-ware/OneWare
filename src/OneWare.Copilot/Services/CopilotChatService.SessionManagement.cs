using System.Reactive.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using System.IO;
using Microsoft.Extensions.Logging;
using OneWare.Essentials.Models;
using OneWare.Essentials.Services;

namespace OneWare.Copilot.Services;

/// <summary>
/// Session communication: chats that opt in can list each other (<c>list_sessions</c>) and send each other
/// messages (<c>send_session_message</c>). The runtime delivers a received message as a
/// <see cref="SystemNotificationEvent"/> that wakes the receiving agent; it is peer text, never the user's approval.
/// </summary>
public abstract partial class CopilotChatServiceBase
{
    private const string PeerMessageMetadataKey = "peerMessage";

    private IDisposable? _sessionCommunicationSubscription;

    /// <summary>
    /// Applies the session communication setting to <paramref name="session"/> and keeps it applied while the
    /// setting changes. The policy is live runtime state, so a resumed session needs it again as well.
    /// </summary>
    private async Task ApplySessionCommunicationAsync(CopilotSession session)
    {
        _sessionCommunicationSubscription ??= settingsService
            .GetSettingObservable<string>(CopilotModule.CopilotSessionCommunicationSettingKey)
            .Skip(1)
            .Subscribe(_ignored =>
            {
                if (_session is { } current) _ = ConfigureSessionCommunicationAsync(current);
            });

        await ConfigureSessionCommunicationAsync(session);
    }

    private async Task ConfigureSessionCommunicationAsync(CopilotSession session)
    {
        var scope = ResolveSessionCommunicationScope(
            settingsService.GetSettingValue<string>(CopilotModule.CopilotSessionCommunicationSettingKey));

        try
        {
            await session.Rpc.Management.ConfigureAsync(
                enabled: scope != null,
                scope: scope,
                tools: scope == null
                    ? null
                    : new SessionManagementToolOverrides { Create = false, Close = false });
        }
        catch (Exception e)
        {
            // Chats still work without it, they just can't reach each other.
            ContainerLocator.Container.Resolve<ILogger>().LogWarning(e,
                "Could not configure session communication for Copilot session {SessionId}.", session.SessionId);
        }
    }

    /// <summary>The peer boundary for a setting value, or <see langword="null"/> when communication is off.</summary>
    internal static SessionManagementScope? ResolveSessionCommunicationScope(string? setting) => setting switch
    {
        CopilotModule.SessionCommunicationOff => null,
        CopilotModule.SessionCommunicationAllLocal => SessionManagementScope.All,
        // Chats of one service share a runtime process, so this reaches exactly the chats open in OneWare.
        _ => SessionManagementScope.InProcess
    };

    /// <summary>
    /// Why the selected agent must not use a session communication tool, or <see langword="null"/>.
    /// A read-only agent may look at other chats but not message them: the receiving chat could make the
    /// changes the read-only agent is not allowed to make.
    /// </summary>
    internal static string? GetSessionCommunicationDenyReason(string toolName, ChatAgentDefinition agent)
    {
        if (agent.Tools != null && !agent.Tools.Contains(toolName, StringComparer.OrdinalIgnoreCase))
            return $"The {agent.DisplayName} agent is not allowed to use '{toolName}'.";

        if (agent.IsReadOnly &&
            string.Equals(toolName, CopilotSessionConfiguration.SendSessionMessageToolName, StringComparison.Ordinal))
            return $"Messaging other chats is not allowed in {agent.DisplayName} mode, because they could make " +
                   "changes for you. Ask the user to switch to Agent mode.";

        return null;
    }

    // ── @mentions ─────────────────────────────────────────────────────────────

    private const int MaxMentionNameLength = 64;

    // Sessions the user picked after "@" since the last send. Touched from the UI and from sends.
    private readonly List<ChatMentionCandidate> _pendingMentions = new();

    /// <summary>The other chats this one can reach, as the runtime reports them (the caller is never listed).</summary>
    public async Task<IReadOnlyList<ChatMentionCandidate>> GetMentionCandidatesAsync(
        CancellationToken cancellationToken = default)
    {
        if (_session is not { } session ||
            ResolveSessionCommunicationScope(
                settingsService.GetSettingValue<string>(CopilotModule.CopilotSessionCommunicationSettingKey)) == null)
            return [];

        try
        {
            var result = await session.Rpc.Management.ListAsync(cancellationToken: cancellationToken);
            return BuildMentionCandidates(result.Sessions ?? []);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            ContainerLocator.Container.Resolve<ILogger>().LogWarning(e, "Could not list Copilot sessions to mention.");
            return [];
        }
    }

    public void AddMention(ChatMentionCandidate candidate)
    {
        lock (_pendingMentions)
        {
            _pendingMentions.RemoveAll(x => x.Id == candidate.Id);
            _pendingMentions.Add(candidate);
        }
    }

    internal static IReadOnlyList<ChatMentionCandidate> BuildMentionCandidates(IEnumerable<ManagedSessionInfo> sessions) =>
        sessions
            .Where(x => !string.IsNullOrWhiteSpace(x.SessionId))
            .Select(x => new ChatMentionCandidate(x.SessionId, BuildMentionName(x.Name, x.SessionId))
            {
                Description = string.Join(" · ", new[]
                {
                    x.State,
                    x.Model,
                    string.IsNullOrWhiteSpace(x.Cwd) ? null : Path.GetFileName(x.Cwd.TrimEnd('/', '\\'))
                }.Where(part => !string.IsNullOrWhiteSpace(part)))
            })
            .OrderBy(x => x.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>A session's name on one line and short enough to type after "@", like a chat title.</summary>
    internal static string BuildMentionName(string? name, string sessionId)
    {
        if (string.IsNullOrWhiteSpace(name)) return sessionId.Length > 8 ? sessionId[..8] : sessionId;

        var normalized = Regex.Replace(name.Trim(), "\\s+", " ");
        return normalized.Length > MaxMentionNameLength ? normalized[..MaxMentionNameLength].Trim() : normalized;
    }

    /// <summary>
    /// Turns the mentions still present in <paramref name="prompt"/> into session references and forgets all
    /// pending mentions. A mention only names the session for the agent; it sends nothing and grants nothing.
    /// </summary>
    private List<AttachmentSessionReference> TakeSessionMentions(string prompt)
    {
        List<ChatMentionCandidate> mentions;
        lock (_pendingMentions)
        {
            mentions = _pendingMentions.ToList();
            _pendingMentions.Clear();
        }

        return BuildSessionReferences(prompt, mentions);
    }

    internal static List<AttachmentSessionReference> BuildSessionReferences(string prompt,
        IEnumerable<ChatMentionCandidate> mentions)
    {
        var references = new List<AttachmentSessionReference>();
        foreach (var mention in mentions)
        {
            var index = prompt.IndexOf("@" + mention.DisplayName, StringComparison.Ordinal);
            if (index < 0) continue;

            references.Add(new AttachmentSessionReference
            {
                SessionId = mention.Id,
                DisplayName = mention.DisplayName,
                MentionIndex = index
            });
        }

        return references;
    }

    /// <summary>Shows a message another session sent to this chat.</summary>
    private bool HandlePeerMessage(SystemNotificationEvent notification)
    {
        if (!TryGetPeerMessage(notification.Data, out var message)) return false;

        RaiseEvent(message);
        return true;
    }

    /// <summary>
    /// Reads the peer message the runtime attaches to a system notification as
    /// <c>{"peerMessage": {"senderSessionId", "senderName", "content"}}</c>.
    /// </summary>
    internal static bool TryGetPeerMessage(SystemNotificationData? data, out ChatPeerMessageEvent message)
    {
        message = null!;
        if (data?.Kind is not SystemNotificationUnclassified { Metadata: { ValueKind: JsonValueKind.Object } metadata })
            return false;
        if (!metadata.TryGetProperty(PeerMessageMetadataKey, out var peer) || peer.ValueKind != JsonValueKind.Object)
            return false;

        var content = GetString(peer, "content");
        if (string.IsNullOrWhiteSpace(content)) return false;

        var senderId = GetString(peer, "senderSessionId");
        var senderName = GetString(peer, "senderName");
        message = new ChatPeerMessageEvent(
            string.IsNullOrWhiteSpace(senderName) ? senderId ?? "another session" : senderName, senderId, content);
        return true;

        static string? GetString(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
    }
}
