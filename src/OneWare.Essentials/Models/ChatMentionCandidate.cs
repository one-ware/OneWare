namespace OneWare.Essentials.Models;

/// <summary>Something the user can mention with <c>@</c> in a chat prompt.</summary>
/// <param name="Id">Stable id the service resolves the mention with, never the display name.</param>
/// <param name="DisplayName">Text inserted after <c>@</c> and shown in the list.</param>
public sealed record ChatMentionCandidate(string Id, string DisplayName)
{
    /// <summary>Secondary line in the list, for example where the session works.</summary>
    public string? Description { get; init; }
}
