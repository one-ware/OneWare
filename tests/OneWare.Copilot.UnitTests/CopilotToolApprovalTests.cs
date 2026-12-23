using System.Text.Json;
using OneWare.Copilot.Services;
using Xunit;

namespace OneWare.Copilot.UnitTests;

public class CopilotToolApprovalTests
{
    [Theory]
    [InlineData("ls -la", new[] { "ls" })]
    [InlineData("git status", new[] { "git status" })]
    [InlineData("git status && git diff --stat", new[] { "git status", "git diff" })]
    [InlineData("cd src; ls | grep foo", new[] { "cd", "ls", "grep" })]
    [InlineData("make 2>&1 | tail -n 20", new[] { "make", "tail" })]
    [InlineData("/usr/bin/python3 script.py", new[] { "/usr/bin/python3" })]
    [InlineData("./gradlew build", new[] { "./gradlew" })]
    [InlineData("make -j8", new[] { "make" })]
    [InlineData("ls > /dev/null 2>&1", new[] { "ls" })]
    [InlineData("dotnet build &>/dev/null", new[] { "dotnet build" })]
    [InlineData("echo \"a > b\"", new[] { "echo" })]
    [InlineData("echo \"a; rm -rf /\"", new[] { "echo" })]
    [InlineData("Get-ChildItem -Recurse | Select-Object Name", new[] { "Get-ChildItem", "Select-Object" })]
    public void GetCommandPrefixes_ReturnsTheCommandsThatRun(string command, string[] expected)
    {
        Assert.Equal(expected, CopilotToolApproval.GetCommandPrefixes(command));
    }

    [Theory]
    [InlineData("echo $(rm -rf /)")]
    [InlineData("echo `whoami`")]
    [InlineData("sudo apt install foo")]
    [InlineData("bash -c 'rm -rf /'")]
    [InlineData("ls | xargs rm")]
    [InlineData("find . -name '*.o' -delete")]
    [InlineData("(cd src && make)")]
    [InlineData("ls\nrm -rf /")]
    [InlineData("echo \"unterminated")]
    [InlineData("   ")]
    [InlineData("FOO=1 dotnet test")]
    [InlineData("LD_PRELOAD=/tmp/x.so ls")]
    [InlineData("GIT_EXTERNAL_DIFF=./x git diff")]
    [InlineData("echo x > ~/.bashrc")]
    [InlineData("echo x >> ~/.bashrc")]
    [InlineData("ls &> out.txt")]
    [InlineData("cat a >| b")]
    [InlineData("git -c alias.x=!sh x")]
    [InlineData("git -C repo status")]
    [InlineData("docker -H tcp://host ps")]
    public void GetCommandPrefixes_RefusesCommandsItCannotJudge(string command)
    {
        Assert.Null(CopilotToolApproval.GetCommandPrefixes(command));
    }

    [Fact]
    public void GetCommandPrefixes_KeepsCommandsRunByPathApartFromTheirName()
    {
        Assert.Equal(["./ls"], CopilotToolApproval.GetCommandPrefixes("./ls"));
        Assert.Equal(["/tmp/x/git status"], CopilotToolApproval.GetCommandPrefixes("/tmp/x/git status"));
    }

    [Fact]
    public void ForTool_ScopesTerminalApprovalsToTheCommands()
    {
        var args = JsonDocument.Parse("""{"command":"git status && ls"}""").RootElement;

        var scope = CopilotToolApproval.ForTool(CopilotToolApproval.TerminalToolName, "Execute In Terminal", args);

        Assert.NotNull(scope);
        Assert.Equal(["tool:runTerminalCommand:git status", "tool:runTerminalCommand:ls"], scope.Keys);
        Assert.Equal("Allow \"git status\", \"ls\" in this chat", scope.Label);
    }

    [Fact]
    public void ForTool_ReadsArgumentsEncodedAsString()
    {
        var args = JsonSerializer.SerializeToElement("""{"command":"ls"}""");

        var scope = CopilotToolApproval.ForTool(CopilotToolApproval.TerminalToolName, null, args);

        Assert.Equal(["tool:runTerminalCommand:ls"], scope?.Keys);
    }

    [Fact]
    public void ForTool_OffersNoChatApprovalForUnclearCommands()
    {
        var args = JsonDocument.Parse("""{"command":"sudo rm -rf /"}""").RootElement;

        Assert.Null(CopilotToolApproval.ForTool(CopilotToolApproval.TerminalToolName, null, args));
    }

    [Fact]
    public void ForTool_ApprovesOtherToolsAsAWhole()
    {
        var scope = CopilotToolApproval.ForTool("compileProject", "Compile Project", null);

        Assert.Equal(["tool:compileProject"], scope?.Keys);
        Assert.Equal("Allow Compile Project in this chat", scope?.Label);
    }
}
