using OneWare.Essentials.Models;

namespace OneWare.Chat.ViewModels;

/// <summary>Finds the <c>@</c> mention the caret is in and inserts a chosen candidate.</summary>
internal static class ChatMentionQuery
{
    /// <summary>How far before the caret an <c>@</c> may be. Mention names are at most 64 characters.</summary>
    private const int MaxQueryLength = 64;

    /// <summary>
    /// Whether the caret is right after <c>@query</c>, where <c>@</c> starts the prompt or follows whitespace (so
    /// e-mail addresses don't count) and nothing in between is a line break.
    /// </summary>
    public static bool TryFind(string? text, int caret, out int start, out string query)
    {
        start = -1;
        query = string.Empty;
        if (string.IsNullOrEmpty(text) || caret <= 0 || caret > text.Length) return false;

        var limit = Math.Max(0, caret - MaxQueryLength - 1);
        for (var i = caret - 1; i >= limit; i--)
        {
            var c = text[i];
            if (c is '\n' or '\r') return false;
            if (c != '@') continue;
            if (i > 0 && !char.IsWhiteSpace(text[i - 1])) return false;

            query = text[(i + 1)..caret];
            if (query.Length > 0 && char.IsWhiteSpace(query[0])) return false;

            start = i;
            return true;
        }

        return false;
    }

    /// <summary>Candidates whose name contains <paramref name="query" />, names starting with it first.</summary>
    public static List<ChatMentionCandidate> Filter(IEnumerable<ChatMentionCandidate> candidates, string query) =>
        candidates
            .Where(x => x.DisplayName.Contains(query, StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(x => x.DisplayName.StartsWith(query, StringComparison.CurrentCultureIgnoreCase) ? 0 : 1)
            .ToList();

    /// <summary>Replaces <c>@query</c> (from <paramref name="start" /> to the caret) with <c>@Name </c>.</summary>
    public static string Insert(string text, int start, int caret, ChatMentionCandidate candidate, out int newCaret)
    {
        var inserted = "@" + candidate.DisplayName + " ";
        var rest = text[caret..];
        // Don't double the space when the mention is inserted before existing text that starts with one.
        if (rest.StartsWith(' ')) inserted = inserted[..^1];
        newCaret = start + inserted.Length + (rest.StartsWith(' ') ? 1 : 0);
        return text[..start] + inserted + rest;
    }
}
