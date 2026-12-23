namespace OneWare.Chat.ViewModels;

/// <summary>
/// Prompts the user sent, newest last, to bring them back into the input with the arrow keys like in a shell.
/// While navigating, the text the user had typed is kept and restored when they move past the newest prompt.
/// </summary>
public sealed class ChatPromptHistory
{
    public const int MaxEntries = 100;

    private readonly List<string> _entries = [];

    // Position in _entries while navigating; -1 while not navigating.
    private int _index = -1;
    private string _draft = string.Empty;

    public IReadOnlyList<string> Entries => _entries;

    public bool IsNavigating => _index >= 0;

    /// <summary>Adds a sent prompt. A repeated prompt moves to the end instead of being stored twice.</summary>
    public void Add(string? prompt)
    {
        Reset();
        if (string.IsNullOrWhiteSpace(prompt)) return;

        prompt = prompt.Trim();
        _entries.Remove(prompt);
        _entries.Add(prompt);
        if (_entries.Count > MaxEntries) _entries.RemoveRange(0, _entries.Count - MaxEntries);
    }

    /// <summary>Replaces the entries, e.g. with the stored ones on startup.</summary>
    public void Load(IEnumerable<string>? prompts)
    {
        _entries.Clear();
        foreach (var prompt in prompts ?? []) Add(prompt);
    }

    /// <summary>Moves to the previous (older) prompt.</summary>
    /// <param name="current">The text in the input, kept as the draft when navigation starts.</param>
    /// <param name="text">The prompt to show.</param>
    public bool TryPrevious(string? current, out string text)
    {
        text = string.Empty;
        if (_entries.Count == 0) return false;

        if (_index < 0)
        {
            _draft = current ?? string.Empty;
            _index = _entries.Count;
        }

        if (_index == 0) return false;

        _index--;
        text = _entries[_index];
        return true;
    }

    /// <summary>Moves to the next (newer) prompt, and past the newest one back to the draft.</summary>
    public bool TryNext(out string text)
    {
        text = string.Empty;
        if (_index < 0) return false;

        _index++;
        if (_index >= _entries.Count)
        {
            text = _draft;
            Reset();
            return true;
        }

        text = _entries[_index];
        return true;
    }

    /// <summary>Ends navigation, e.g. because the user edited the text.</summary>
    public void Reset()
    {
        _index = -1;
        _draft = string.Empty;
    }
}
