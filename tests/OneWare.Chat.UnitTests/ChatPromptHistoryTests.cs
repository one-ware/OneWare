using OneWare.Chat.ViewModels;
using Xunit;

namespace OneWare.Chat.UnitTests;

public class ChatPromptHistoryTests
{
    [Fact]
    public void PreviousWalksBackFromNewestAndStopsAtOldest()
    {
        var history = new ChatPromptHistory();
        history.Add("first");
        history.Add("second");

        Assert.True(history.TryPrevious("draft", out var text));
        Assert.Equal("second", text);
        Assert.True(history.TryPrevious(text, out text));
        Assert.Equal("first", text);
        Assert.False(history.TryPrevious(text, out _));
    }

    [Fact]
    public void NextPastNewestRestoresDraftAndEndsNavigation()
    {
        var history = new ChatPromptHistory();
        history.Add("first");
        history.Add("second");

        history.TryPrevious("my draft", out _);
        history.TryPrevious("second", out _);

        Assert.True(history.TryNext(out var text));
        Assert.Equal("second", text);
        Assert.True(history.TryNext(out text));
        Assert.Equal("my draft", text);
        Assert.False(history.IsNavigating);
        Assert.False(history.TryNext(out _));
    }

    [Fact]
    public void EmptyHistoryDoesNotNavigate()
    {
        var history = new ChatPromptHistory();

        Assert.False(history.TryPrevious("text", out _));
        Assert.False(history.IsNavigating);
    }

    [Fact]
    public void RepeatedPromptMovesToTheEnd()
    {
        var history = new ChatPromptHistory();
        history.Add("a");
        history.Add("b");
        history.Add(" a ");
        history.Add("   ");

        Assert.Equal(["b", "a"], history.Entries);
    }

    [Fact]
    public void KeepsOnlyTheNewestEntries()
    {
        var history = new ChatPromptHistory();
        for (var i = 0; i < ChatPromptHistory.MaxEntries + 5; i++) history.Add($"prompt {i}");

        Assert.Equal(ChatPromptHistory.MaxEntries, history.Entries.Count);
        Assert.Equal("prompt 5", history.Entries[0]);
    }

    [Fact]
    public void AddingEndsNavigation()
    {
        var history = new ChatPromptHistory();
        history.Add("first");
        history.TryPrevious("", out _);

        history.Add("second");

        Assert.False(history.IsNavigating);
        Assert.True(history.TryPrevious("", out var text));
        Assert.Equal("second", text);
    }
}
