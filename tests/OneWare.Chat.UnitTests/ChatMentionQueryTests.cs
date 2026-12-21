using System.Linq;
using OneWare.Chat.ViewModels;
using OneWare.Essentials.Models;
using Xunit;

namespace OneWare.Chat.UnitTests;

public sealed class ChatMentionQueryTests
{
    [Theory]
    [InlineData("@", 1, 0, "")]
    [InlineData("@Fix", 4, 0, "Fix")]
    [InlineData("Ask @Fix the", 12, 4, "Fix the")]
    [InlineData("line one\n@Re", 12, 9, "Re")]
    public void TryFind_FindsTheMentionAtTheCaret(string text, int caret, int start, string query)
    {
        Assert.True(ChatMentionQuery.TryFind(text, caret, out var foundStart, out var foundQuery));
        Assert.Equal(start, foundStart);
        Assert.Equal(query, foundQuery);
    }

    [Theory]
    [InlineData("mail me@example.com", 19)] // not after whitespace
    [InlineData("@ foo", 5)] // query starts with a space
    [InlineData("@foo\nbar", 8)] // line break in between
    [InlineData("no mention", 10)]
    [InlineData("@foo", 0)]
    public void TryFind_IgnoresTextThatIsNoMention(string text, int caret)
    {
        Assert.False(ChatMentionQuery.TryFind(text, caret, out _, out _));
    }

    [Fact]
    public void Filter_PutsNamesStartingWithTheQueryFirst()
    {
        var candidates = new[]
        {
            new ChatMentionCandidate("1", "Review the UART"),
            new ChatMentionCandidate("2", "UART driver"),
            new ChatMentionCandidate("3", "Blink LED")
        };

        Assert.Equal(["2", "1"], ChatMentionQuery.Filter(candidates, "uart").Select(x => x.Id));
        Assert.Equal(3, ChatMentionQuery.Filter(candidates, "").Count);
    }

    [Fact]
    public void Insert_ReplacesTheQueryWithTheName()
    {
        var candidate = new ChatMentionCandidate("1", "UART driver");

        Assert.Equal("Ask @UART driver ", ChatMentionQuery.Insert("Ask @ua", 4, 7, candidate, out var caret));
        Assert.Equal(17, caret);

        // Before existing text that starts with a space, no second space is added.
        Assert.Equal("Ask @UART driver now", ChatMentionQuery.Insert("Ask @ua now", 4, 7, candidate, out caret));
        Assert.Equal(17, caret);
    }
}
