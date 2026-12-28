#pragma warning disable GHCP001 // The command types of the SDK are experimental
using System.Linq;
using GitHub.Copilot.Rpc;
using OneWare.Copilot.Services;
using OneWare.Essentials.Models;
using Xunit;

namespace OneWare.Copilot.UnitTests;

public class CopilotCommandTests
{
    [Theory]
    [InlineData("/remote", "remote", "")]
    [InlineData(" /remote on ", "remote", "on")]
    [InlineData("/compact keep the\nUART part", "compact", "keep the\nUART part")]
    public void CommandsAreParsed(string prompt, string name, string input)
    {
        Assert.True(CopilotChatServiceBase.TryParseCommand(prompt, out var parsedName, out var parsedInput));
        Assert.Equal(name, parsedName);
        Assert.Equal(input, parsedInput);
    }

    [Theory]
    [InlineData("/home/me/file.vhd is broken")]
    [InlineData("/")]
    [InlineData("/ remote")]
    [InlineData("run /remote")]
    public void OtherPromptsAreNoCommands(string prompt)
    {
        Assert.False(CopilotChatServiceBase.TryParseCommand(prompt, out _, out _));
    }

    [Fact]
    public void CommandsWithAnOwnControlAreNotOffered()
    {
        SlashCommandInfo[] commands =
        [
            Command("remote", new SlashCommandInput
            {
                Hint = "[on|off]", Choices = [new SlashCommandInputChoice { Name = "on", Description = "Turn on" }]
            }),
            Command("compact"), Command("allow-all"), Command("permissions"), Command("model")
        ];

        var offered = CopilotChatServiceBase.BuildCommands(commands, true);

        Assert.Equal(["compact", "remote"], offered.Select(x => x.Name));
        Assert.Equal("on", Assert.Single(offered[1].Choices).Name);
        Assert.Equal("[on|off]", offered[1].InputHint);

        // Remote sessions need a GitHub account
        Assert.Equal(["compact"], CopilotChatServiceBase.BuildCommands(commands, false).Select(x => x.Name));
    }

    [Fact]
    public void ResultsAreDescribed()
    {
        var text = Assert.IsType<ChatMessageEvent>(CopilotChatServiceBase.DescribeCommandResult("usage",
            new SlashCommandInvocationResultText { Text = "\u001b[1mUsage\u001b[0m\n  Requests: 0" }));
        Assert.Equal("```text\nUsage\n  Requests: 0\n```", text.Content);

        var markdown = Assert.IsType<ChatMessageEvent>(CopilotChatServiceBase.DescribeCommandResult("env",
            new SlashCommandInvocationResultText { Text = "**Skills**\n\n- a", Markdown = true }));
        Assert.Equal("**Skills**\n\n- a", markdown.Content);

        // Every output is a message of its own
        Assert.NotEqual(text.MessageId, markdown.MessageId);

        Assert.Equal("/compact completed.", Assert.IsType<ChatMessageEvent>(
            CopilotChatServiceBase.DescribeCommandResult("compact", new SlashCommandInvocationResultCompleted())).Content);
    }

    [Fact]
    public void ErrorsShowTheMessageOfTheRuntime()
    {
        Assert.Equal("Nothing to compact.", CopilotChatServiceBase.GetCommandError(
            "Communication error with Copilot CLI: Request session.commands.invoke failed with message: Nothing to compact."));
        Assert.Equal("Timeout", CopilotChatServiceBase.GetCommandError("Timeout"));
    }

    private static SlashCommandInfo Command(string name, SlashCommandInput? input = null) =>
        new() { Name = name, Description = name, Input = input, Kind = SlashCommandKind.Builtin };
}
