using OneWare.Essentials.Models;

namespace OneWare.Chat.ViewModels;

/// <summary>An entry of the suggestion list above the chat input.</summary>
/// <param name="DisplayName">Text of the entry.</param>
/// <param name="Description">Secondary line.</param>
public sealed record ChatInputSuggestion(string DisplayName, string? Description)
{
    /// <summary>The mention to insert, for a suggestion after <c>@</c>.</summary>
    public ChatMentionCandidate? Mention { get; init; }

    /// <summary>What replaces the part being typed, for a suggestion of a <c>/</c> command.</summary>
    public string? CommandText { get; init; }
}
