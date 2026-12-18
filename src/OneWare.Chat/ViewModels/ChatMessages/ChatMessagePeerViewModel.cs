using System.Runtime.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using OneWare.Essentials.Controls;

namespace OneWare.Chat.ViewModels.ChatMessages;

/// <summary>
/// A message another chat session sent to this chat. Shown apart from the user's own messages, because it
/// was written by an agent and carries no approval of the user.
/// </summary>
public class ChatMessagePeerViewModel(string senderName, string? senderSessionId, string content)
    : ObservableObject, IChatMessage, IEstimatedHeightItem
{
    [DataMember] public string SenderName { get; } = senderName;

    [DataMember] public string? SenderSessionId { get; } = senderSessionId;

    [DataMember] public string Content { get; } = content;

    public string Header => $"Message from {SenderName}";

    /// <summary>Header line plus the bubble.</summary>
    public double EstimateHeight(double width) => 24 + ChatHeightEstimation.EstimateMarkdown(Content, width);
}
