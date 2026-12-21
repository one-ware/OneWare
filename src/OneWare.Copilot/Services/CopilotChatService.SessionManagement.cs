using System.Collections.Concurrent;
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
    /// Live sessions of the chats loaded in this OneWare instance. Chats of one service share a runtime process, but
    /// other services (e.g. OneWare Cloud) run their own, so "Chats in OneWare" uses the scope of all local sessions
    /// and limits listing and messaging to these.
    /// </summary>
    private static readonly ConcurrentDictionary<string, byte> OneWareSessionIds = new(StringComparer.Ordinal);

    internal static bool IsOneWareSession(string? sessionId) =>
        !string.IsNullOrWhiteSpace(sessionId) && OneWareSessionIds.ContainsKey(sessionId);

    // Title of the chat, shown to other chats as the session's name. Null until the chat has a real title.
    private string? _sessionName;

    // Whether a chat shows this instance; a session without one is hidden from other chats.
    private bool _attached = true;

    public bool IsReachableByOtherChats =>
        ResolveSessionCommunicationScope(
            settingsService.GetSettingValue<string>(CopilotModule.CopilotSessionCommunicationSettingKey)) != null;

    public void SetAttached(bool attached)
    {
        _attached = attached;
        if (_session is not { } session) return;

        if (attached) OneWareSessionIds[session.SessionId] = 0;
        else UnregisterOneWareSession(session.SessionId);
    }

    /// <summary>Whether the setting limits session communication to the chats open in OneWare.</summary>
    private bool IsSessionCommunicationOneWareOnly =>
        IsOneWareOnlyScope(settingsService.GetSettingValue<string>(CopilotModule.CopilotSessionCommunicationSettingKey));

    internal static bool IsOneWareOnlyScope(string? setting) =>
        setting is not (CopilotModule.SessionCommunicationOff or CopilotModule.SessionCommunicationAllLocal);

    public void SetSessionName(string name)
    {
        name = name.Trim();
        if (name.Length > 100) name = name[..100].Trim();

        // A new chat has no name yet; the runtime keeps the name of the previous session, which is not reused.
        if (name.Length == 0)
        {
            _sessionName = null;
            return;
        }

        if (string.Equals(name, _sessionName, StringComparison.Ordinal)) return;

        _sessionName = name;
        if (_session is { } session) _ = ApplySessionNameAsync(session);
    }

    private async Task ApplySessionNameAsync(CopilotSession session)
    {
        if (_sessionName is not { } name) return;

        try
        {
            await session.Rpc.Name.SetAsync(name);
        }
        catch (Exception e)
        {
            ContainerLocator.Container.Resolve<ILogger>().LogDebug(e,
                "Could not name Copilot session {SessionId}.", session.SessionId);
        }
    }

    private static void UnregisterOneWareSession(string? sessionId)
    {
        if (!string.IsNullOrWhiteSpace(sessionId)) OneWareSessionIds.TryRemove(sessionId, out _);
    }

    /// <summary>
    /// Applies the session communication setting to <paramref name="session"/> and keeps it applied while the
    /// setting changes. The policy is live runtime state, so a resumed session needs it again as well.
    /// </summary>
    private async Task ApplySessionCommunicationAsync(CopilotSession session)
    {
        if (_attached) OneWareSessionIds[session.SessionId] = 0;
        await ApplySessionNameAsync(session);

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
        // Chats of different services run in different runtime processes, so chats see each other across processes.
        // "Chats in OneWare" is limited to them by the tool hooks (see FilterSessionList and
        // GetSessionMessageTargetDenyReason).
        _ => SessionManagementScope.All
    };

    /// <summary>
    /// The <c>list_sessions</c> result (<c>{"sessions":[...]}</c>) without the sessions <paramref name="keep"/>
    /// rejects, or <see langword="null"/> when it is not such a result.
    /// </summary>
    internal static string? FilterSessionList(string? json, Func<string?, bool> keep)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        try
        {
            if (System.Text.Json.Nodes.JsonNode.Parse(json) is not System.Text.Json.Nodes.JsonObject root ||
                root["sessions"] is not System.Text.Json.Nodes.JsonArray sessions) return null;

            for (var i = sessions.Count - 1; i >= 0; i--)
            {
                var id = (sessions[i] as System.Text.Json.Nodes.JsonObject)?["sessionId"]?.GetValue<string>();
                if (!keep(id)) sessions.RemoveAt(i);
            }

            return root.ToJsonString();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Why <c>send_session_message</c> must not reach its target, or <see langword="null"/>. With "Chats in OneWare"
    /// only sessions of chats open in OneWare can be messaged, by their exact id.
    /// </summary>
    internal static string? GetSessionMessageTargetDenyReason(JsonElement? toolArgs, Func<string?, bool> isAllowed)
    {
        var args = toolArgs;
        if (args is { ValueKind: JsonValueKind.String } encoded)
        {
            try
            {
                args = JsonDocument.Parse(encoded.GetString() ?? "{}").RootElement.Clone();
            }
            catch (JsonException)
            {
                args = null;
            }
        }

        string? target = null;
        if (args is { ValueKind: JsonValueKind.Object } obj &&
            obj.TryGetProperty("session_id", out var id) && id.ValueKind == JsonValueKind.String)
            target = id.GetString();

        return isAllowed(target)
            ? null
            : "Only chats open in OneWare can be messaged. Use a session_id exactly as list_sessions returns it.";
    }

    /// <summary>Limits what <c>list_sessions</c> shows to the chats open in OneWare, if the setting asks for it.</summary>
    private Task<PostToolUseHookOutput?> OnPostToolUseAsync(PostToolUseHookInput input, HookInvocation invocation)
    {
        if (input.ToolName != "list_sessions" || !IsSessionCommunicationOneWareOnly ||
            input.ToolResult is not { ValueKind: JsonValueKind.Object } result ||
            !result.TryGetProperty("textResultForLlm", out var text) || text.ValueKind != JsonValueKind.String)
            return Task.FromResult<PostToolUseHookOutput?>(null);

        var filtered = FilterSessionList(text.GetString(), IsOneWareSession);
        if (filtered == null) return Task.FromResult<PostToolUseHookOutput?>(null);

        return Task.FromResult<PostToolUseHookOutput?>(new PostToolUseHookOutput
        {
            // The runtime takes the result in the shape it reports it.
            ModifiedResult = new Dictionary<string, object?>
            {
                ["textResultForLlm"] = filtered,
                ["resultType"] = "success"
            }
        });
    }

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
            var sessions = result.Sessions ?? [];
            return BuildMentionCandidates(IsSessionCommunicationOneWareOnly
                ? sessions.Where(x => IsOneWareSession(x.SessionId))
                : sessions);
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
