#pragma warning disable GHCP001 // Session management is experimental in the SDK.
using System.Collections.Generic;
using System.Text.Json;
using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using OneWare.Copilot.Services;
using OneWare.Essentials.Models;
using Xunit;

namespace OneWare.Copilot.UnitTests;

public sealed class CopilotSessionCommunicationTests
{
    private static SystemNotificationData Notification(string? metadataJson) => new()
    {
        Content = "<peer_message>...</peer_message>",
        Kind = new SystemNotificationUnclassified
        {
            Metadata = metadataJson == null ? null : JsonDocument.Parse(metadataJson).RootElement.Clone()
        }
    };

    [Fact]
    public void TryGetPeerMessage_ReadsSenderAndContent()
    {
        // Shape the runtime (CLI 1.0.112) sends for a send_session_message delivery.
        var data = Notification("""
            {"peerMessage":{"senderSessionId":"41691167","senderName":"Fix the UART","content":"ping"}}
            """);

        Assert.True(CopilotChatServiceBase.TryGetPeerMessage(data, out var message));
        Assert.Equal("Fix the UART", message.SenderName);
        Assert.Equal("41691167", message.SenderSessionId);
        Assert.Equal("ping", message.Content);
        Assert.Null(message.AgentId);
    }

    [Fact]
    public void TryGetPeerMessage_FallsBackToSessionIdWithoutName()
    {
        var data = Notification("""{"peerMessage":{"senderSessionId":"41691167","content":"ping"}}""");

        Assert.True(CopilotChatServiceBase.TryGetPeerMessage(data, out var message));
        Assert.Equal("41691167", message.SenderName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("""{"other":{}}""")]
    [InlineData("""{"peerMessage":{"senderName":"A","content":"  "}}""")]
    [InlineData("""{"peerMessage":"text"}""")]
    public void TryGetPeerMessage_IgnoresOtherNotifications(string? metadataJson)
    {
        Assert.False(CopilotChatServiceBase.TryGetPeerMessage(Notification(metadataJson), out _));
    }

    [Fact]
    public void TryGetPeerMessage_IgnoresRuntimeNotificationKinds()
    {
        var data = new SystemNotificationData
        {
            Content = "done",
            Kind = new SystemNotificationShellCompleted { ShellId = "1", Description = "make" }
        };

        Assert.False(CopilotChatServiceBase.TryGetPeerMessage(data, out _));
    }

    [Fact]
    public void ResolveSessionCommunicationScope_MapsSetting()
    {
        Assert.Null(CopilotChatServiceBase.ResolveSessionCommunicationScope(CopilotModule.SessionCommunicationOff));
        Assert.Equal(SessionManagementScope.All,
            CopilotChatServiceBase.ResolveSessionCommunicationScope(CopilotModule.SessionCommunicationOneWare));
        Assert.Equal(SessionManagementScope.All,
            CopilotChatServiceBase.ResolveSessionCommunicationScope(CopilotModule.SessionCommunicationAllLocal));
        // Unknown or unset values fall back to the default.
        Assert.Equal(SessionManagementScope.All,
            CopilotChatServiceBase.ResolveSessionCommunicationScope(null));
    }

    [Fact]
    public void BuildAvailableTools_AllowsOnlyListAndMessage()
    {
        var tools = CopilotSessionConfiguration.BuildAvailableTools();

        Assert.Contains("builtin:list_sessions", tools);
        Assert.Contains("builtin:send_session_message", tools);
        Assert.DoesNotContain("builtin:create_session", tools);
        Assert.DoesNotContain("builtin:close_session", tools);
    }

    private static ChatAgentDefinition Agent(bool readOnly, IReadOnlyList<string>? tools = null) => new()
    {
        Id = "test",
        DisplayName = "Ask",
        IsReadOnly = readOnly,
        Tools = tools
    };

    [Fact]
    public void ReadOnlyAgent_MayListButNotMessage()
    {
        var agent = Agent(readOnly: true);

        Assert.Null(CopilotChatServiceBase.GetSessionCommunicationDenyReason("list_sessions", agent));
        Assert.NotNull(CopilotChatServiceBase.GetSessionCommunicationDenyReason("send_session_message", agent));
        Assert.Null(CopilotChatServiceBase.GetSessionCommunicationDenyReason("send_session_message",
            Agent(readOnly: false)));
    }

    [Fact]
    public void AgentWithToolList_NeedsSessionToolsListed()
    {
        Assert.NotNull(CopilotChatServiceBase.GetSessionCommunicationDenyReason("list_sessions",
            Agent(readOnly: false, ["readFile"])));
        Assert.Null(CopilotChatServiceBase.GetSessionCommunicationDenyReason("list_sessions",
            Agent(readOnly: false, ["list_sessions"])));
    }
}

public sealed class CopilotSessionMentionTests
{
    [Fact]
    public void BuildSessionReferences_KeepsOnlyMentionsStillInThePrompt()
    {
        var mentions = new[]
        {
            new ChatMentionCandidate("b", "UART driver"),
            new ChatMentionCandidate("c", "Removed again")
        };

        var references = CopilotChatServiceBase.BuildSessionReferences("Ask @UART driver for the pinout", mentions);

        var reference = Assert.Single(references);
        Assert.Equal("b", reference.SessionId);
        Assert.Equal("UART driver", reference.DisplayName);
        Assert.Equal(4, reference.MentionIndex);
    }

    [Fact]
    public void BuildMentionName_IsOneShortLine()
    {
        Assert.Equal("Fix the UART", CopilotChatServiceBase.BuildMentionName("  Fix\nthe   UART ", "id"));
        Assert.Equal(64, CopilotChatServiceBase.BuildMentionName(new string('x', 200), "id").Length);
        Assert.Equal("ca0eb7fa", CopilotChatServiceBase.BuildMentionName(null, "ca0eb7fa-c678-4549"));
    }

    [Fact]
    public void BuildMentionCandidates_DescribesEachPeer()
    {
        var candidates = CopilotChatServiceBase.BuildMentionCandidates(
        [
            new ManagedSessionInfo
            {
                SessionId = "b", Name = "UART driver", State = "busy", Model = "claude-haiku-5.5",
                Cwd = "/home/user/projects/uart"
            },
            new ManagedSessionInfo { SessionId = "", Name = "Broken" }
        ]);

        var candidate = Assert.Single(candidates);
        Assert.Equal("b", candidate.Id);
        Assert.Equal("busy · claude-haiku-5.5 · uart", candidate.Description);
    }

    [Fact]
    public void FilterSessionList_KeepsOnlyAllowedSessions()
    {
        const string json = "{\"sessions\":[{\"sessionId\":\"a\",\"name\":\"Chat A\"},{\"sessionId\":\"x\"}]}";

        var filtered = CopilotChatServiceBase.FilterSessionList(json, id => id == "a");

        using var document = JsonDocument.Parse(filtered!);
        var session = Assert.Single(document.RootElement.GetProperty("sessions").EnumerateArray());
        Assert.Equal("a", session.GetProperty("sessionId").GetString());
        Assert.Equal("Chat A", session.GetProperty("name").GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not json")]
    [InlineData("{\"other\":1}")]
    public void FilterSessionList_LeavesOtherResultsAlone(string? json)
    {
        Assert.Null(CopilotChatServiceBase.FilterSessionList(json, _ => true));
    }

    [Theory]
    [InlineData("{\"session_id\":\"a\",\"message\":\"hi\"}", true)]
    [InlineData("{\"session_id\":\"x\",\"message\":\"hi\"}", false)]
    [InlineData("{\"message\":\"hi\"}", false)]
    public void GetSessionMessageTargetDenyReason_AllowsOnlyKnownTargets(string args, bool allowed)
    {
        using var document = JsonDocument.Parse(args);

        var reason = CopilotChatServiceBase.GetSessionMessageTargetDenyReason(document.RootElement, id => id == "a");

        Assert.Equal(allowed, reason == null);
    }

    [Fact]
    public void GetSessionMessageTargetDenyReason_ReadsJsonEncodedArguments()
    {
        var encoded = JsonSerializer.SerializeToElement("{\"session_id\":\"a\",\"message\":\"hi\"}");

        Assert.Null(CopilotChatServiceBase.GetSessionMessageTargetDenyReason(encoded, id => id == "a"));
    }

    [Theory]
    [InlineData(CopilotModule.SessionCommunicationOneWare, true)]
    [InlineData(null, true)]
    [InlineData(CopilotModule.SessionCommunicationAllLocal, false)]
    [InlineData(CopilotModule.SessionCommunicationOff, false)]
    public void IsOneWareOnlyScope_MapsSetting(string? setting, bool expected)
    {
        Assert.Equal(expected, CopilotChatServiceBase.IsOneWareOnlyScope(setting));
    }
}
