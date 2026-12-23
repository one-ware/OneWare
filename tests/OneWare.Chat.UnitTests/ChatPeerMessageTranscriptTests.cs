using OneWare.Chat.ViewModels;
using OneWare.Chat.ViewModels.ChatMessages;
using Xunit;

namespace OneWare.Chat.UnitTests;

public sealed class ChatPeerMessageTranscriptTests
{
    [Fact]
    public void PeerMessage_RoundTripsThroughTranscript()
    {
        var peer = new ChatMessagePeerViewModel("Fix the UART", "41691167", "Tests pass on my side.");

        var state = ChatTranscript.BuildMessageState(peer);
        Assert.NotNull(state);
        Assert.True(ChatTranscript.TryCreateMessage(state, out var restored));

        var restoredPeer = Assert.IsType<ChatMessagePeerViewModel>(restored);
        Assert.Equal("Fix the UART", restoredPeer.SenderName);
        Assert.Equal("41691167", restoredPeer.SenderSessionId);
        Assert.Equal("Tests pass on my side.", restoredPeer.Content);
    }

    [Fact]
    public void PeerMessage_DoesNotNameTheChat()
    {
        // The chat name comes from the user's first message, not from a message another chat sent.
        var states = ChatTranscript.BuildStates([new ChatMessagePeerViewModel("Other chat", null, "Hello")]);

        Assert.Equal("Chat", ChatTranscript.BuildChatName(states));
    }
}
