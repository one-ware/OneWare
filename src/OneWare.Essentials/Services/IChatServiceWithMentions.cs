using OneWare.Essentials.Models;

namespace OneWare.Essentials.Services;

/// <summary>
/// Optional extension for chat services that let the user mention something in a prompt with <c>@</c>, for example
/// another chat session. The chat input offers <see cref="GetMentionCandidatesAsync" /> while the user types after
/// <c>@</c>, inserts <c>@DisplayName</c> for the chosen candidate and reports it with <see cref="AddMention" />.
/// </summary>
public interface IChatServiceWithMentions : IChatService
{
    /// <summary>What the user can mention right now. Returns an empty list when nothing can be mentioned.</summary>
    Task<IReadOnlyList<ChatMentionCandidate>> GetMentionCandidatesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The user chose <paramref name="candidate" />. The service applies it to the next prompt it sends if that prompt
    /// still contains <c>@DisplayName</c>, and forgets it after sending.
    /// </summary>
    void AddMention(ChatMentionCandidate candidate);
}
