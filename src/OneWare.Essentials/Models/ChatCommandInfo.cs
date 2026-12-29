namespace OneWare.Essentials.Models;

/// <summary>A command the user can run from the chat input with <c>/</c>.</summary>
/// <param name="Name">Name without the leading slash.</param>
public sealed record ChatCommandInfo(string Name)
{
    /// <summary>What the command does, shown in the list.</summary>
    public string? Description { get; init; }

    /// <summary>Hint for the text after the name, for example <c>[on|off|show]</c>.</summary>
    public string? InputHint { get; init; }

    /// <summary>Other names the command can be found and run with, without the leading slash.</summary>
    public IReadOnlyList<string> Aliases { get; init; } = [];

    /// <summary>Values offered after the name, for example <c>on</c> and <c>off</c>.</summary>
    public IReadOnlyList<ChatCommandChoice> Choices { get; init; } = [];
}

/// <summary>A value a <see cref="ChatCommandInfo" /> accepts after its name.</summary>
public sealed record ChatCommandChoice(string Name)
{
    public string? Description { get; init; }
}
