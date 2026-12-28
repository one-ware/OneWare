using OneWare.Essentials.Models;

namespace OneWare.Chat.ViewModels;

/// <summary>Finds the part of a <c>/command value</c> prompt the caret is in and completes it.</summary>
internal static class ChatCommandQuery
{
    /// <summary>
    /// Whether the prompt starts with <c>/</c> and the caret is in the command name or in the first word after it.
    /// </summary>
    /// <param name="command">The command name if the caret is after it, otherwise <c>null</c>.</param>
    /// <param name="start">Where the part being typed starts.</param>
    /// <param name="query">The part being typed up to the caret, without the slash.</param>
    public static bool TryFind(string? text, int caret, out string? command, out int start, out string query)
    {
        command = null;
        start = -1;
        query = string.Empty;
        if (string.IsNullOrEmpty(text) || text[0] != '/' || caret <= 0 || caret > text.Length) return false;

        var nameEnd = FindWordEnd(text, 1);
        // "/home/me/file" is a path
        if (text.IndexOf('/', 1, nameEnd - 1) >= 0) return false;

        if (caret <= nameEnd)
        {
            start = 0;
            query = text[1..caret];
            return true;
        }

        var valueStart = nameEnd;
        while (valueStart < caret && text[valueStart] is ' ' or '\t') valueStart++;

        // Only the first word is completed, everything after it is free text.
        if (nameEnd == 1 || FindWordEnd(text, valueStart) < caret) return false;

        command = text[1..nameEnd];
        start = valueStart;
        query = text[valueStart..caret];
        return true;
    }

    /// <summary>Suggestions for the part being typed, the ones starting with it first.</summary>
    public static List<ChatInputSuggestion> Filter(IReadOnlyList<ChatCommandInfo> commands, string? command,
        string query)
    {
        if (command == null)
            return commands
                .Select(x => (Command: x, Rank: Rank(x, query)))
                .Where(x => x.Rank >= 0)
                .OrderBy(x => x.Rank)
                .Select(x => new ChatInputSuggestion(
                    string.IsNullOrWhiteSpace(x.Command.InputHint)
                        ? $"/{x.Command.Name}"
                        : $"/{x.Command.Name} {x.Command.InputHint}",
                    x.Command.Description) { CommandText = $"/{x.Command.Name}" })
                .ToList();

        var choices = commands.FirstOrDefault(x => Matches(x, command))?.Choices ?? [];
        return choices
            .Where(x => x.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            .Select(x => new ChatInputSuggestion(x.Name, x.Description) { CommandText = x.Name })
            .ToList();
    }

    /// <summary>Whether the part being typed already is the suggestion, so there is nothing to complete.</summary>
    public static bool IsComplete(string text, int start, ChatInputSuggestion suggestion) =>
        string.Equals(text[start..FindWordEnd(text, start)], suggestion.CommandText,
            StringComparison.OrdinalIgnoreCase);

    /// <summary>Replaces the word at <paramref name="start" /> and puts the caret behind it and a space.</summary>
    public static string Insert(string text, int start, ChatInputSuggestion suggestion, out int newCaret)
    {
        var rest = text[FindWordEnd(text, start)..];
        if (!rest.StartsWith(' ')) rest = " " + rest;

        var inserted = text[..start] + suggestion.CommandText;
        newCaret = inserted.Length + 1;
        return inserted + rest;
    }

    private static int Rank(ChatCommandInfo command, string query)
    {
        if (command.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase)) return 0;
        if (command.Aliases.Any(x => x.StartsWith(query, StringComparison.OrdinalIgnoreCase))) return 1;
        return command.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ? 2 : -1;
    }

    private static bool Matches(ChatCommandInfo command, string name) =>
        string.Equals(command.Name, name, StringComparison.OrdinalIgnoreCase) ||
        command.Aliases.Contains(name, StringComparer.OrdinalIgnoreCase);

    private static int FindWordEnd(string text, int start)
    {
        while (start < text.Length && !char.IsWhiteSpace(text[start])) start++;
        return start;
    }
}
