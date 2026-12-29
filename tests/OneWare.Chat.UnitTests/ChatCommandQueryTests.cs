using System.Linq;
using OneWare.Chat.ViewModels;
using OneWare.Essentials.Models;
using Xunit;

namespace OneWare.Chat.UnitTests;

public sealed class ChatCommandQueryTests
{
    private static readonly ChatCommandInfo[] Commands =
    [
        new("compact") { Description = "Summarize the conversation", InputHint = "focus instructions" },
        new("env"),
        new("every") { Aliases = ["loop"] },
        new("remote")
        {
            InputHint = "[on|off|show]",
            Choices = [new ChatCommandChoice("on"), new ChatCommandChoice("off"), new ChatCommandChoice("show")]
        }
    ];

    [Theory]
    [InlineData("/", 1, null, 0, "")]
    [InlineData("/rem", 4, null, 0, "rem")]
    [InlineData("/remote on", 3, null, 0, "re")]
    [InlineData("/remote ", 8, "remote", 8, "")]
    [InlineData("/remote  of", 11, "remote", 9, "of")]
    public void TryFind_FindsThePartAtTheCaret(string text, int caret, string? command, int start, string query)
    {
        Assert.True(ChatCommandQuery.TryFind(text, caret, out var foundCommand, out var foundStart, out var foundQuery));
        Assert.Equal(command, foundCommand);
        Assert.Equal(start, foundStart);
        Assert.Equal(query, foundQuery);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("/remote", 0)]
    [InlineData("see /remote", 11)] // not at the start
    [InlineData("/home/me/file", 13)] // path
    [InlineData("/home/me", 3)]
    [InlineData("/ foo", 5)]
    [InlineData("/compact the build", 18)] // free text after the first word
    [InlineData("/compact\nfoo", 12)]
    public void TryFind_IgnoresOtherText(string text, int caret)
    {
        Assert.False(ChatCommandQuery.TryFind(text, caret, out _, out _, out _));
    }

    [Fact]
    public void Filter_FindsCommandsByNameAndAlias()
    {
        Assert.Equal(4, ChatCommandQuery.Filter(Commands, null, "").Count);
        Assert.Equal(["/remote"], ChatCommandQuery.Filter(Commands, null, "RE").Select(x => x.CommandText));
        Assert.Equal(["/every"], ChatCommandQuery.Filter(Commands, null, "loo").Select(x => x.CommandText));
        // Names starting with the query come first
        Assert.Equal(["/env", "/every", "/remote"], ChatCommandQuery.Filter(Commands, null, "e").Select(x => x.CommandText));
    }

    [Fact]
    public void Filter_OffersTheValuesOfACommand()
    {
        Assert.Equal(["on", "off", "show"], ChatCommandQuery.Filter(Commands, "remote", "").Select(x => x.CommandText));
        Assert.Equal(["off"], ChatCommandQuery.Filter(Commands, "Remote", "of").Select(x => x.CommandText));
        Assert.Empty(ChatCommandQuery.Filter(Commands, "compact", ""));
        Assert.Empty(ChatCommandQuery.Filter(Commands, "unknown", ""));
    }

    [Theory]
    [InlineData("/re", 0, "/remote", "/remote ", 8)]
    [InlineData("/re on", 0, "/remote", "/remote on", 8)]
    [InlineData("/remote o", 8, "off", "/remote off ", 12)]
    public void Insert_ReplacesTheWord(string text, int start, string inserted, string expected, int expectedCaret)
    {
        var suggestion = new ChatInputSuggestion(inserted, null) { CommandText = inserted };

        Assert.Equal(expected, ChatCommandQuery.Insert(text, start, suggestion, out var caret));
        Assert.Equal(expectedCaret, caret);
    }
}
