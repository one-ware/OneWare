using System;
using System.IO;
using OneWare.Essentials.Helpers;
using Xunit;

namespace OneWare.Essentials.UnitTests;

public class ResolveRealPathTests : IDisposable
{
    private readonly string _root;

    public ResolveRealPathTests()
    {
        _root = ProcessHelper.ResolveRealPath(
            Path.Combine(Path.GetTempPath(), "oneware-realpath-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(Path.Combine(_root, "project", "src"));
        Directory.CreateDirectory(Path.Combine(_root, "secret"));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch
        {
            // Best effort cleanup.
        }
    }

    [Fact]
    public void IsPathInside_AcceptsPathsInTheDirectory()
    {
        var project = Path.Combine(_root, "project");

        Assert.True(ProcessHelper.IsPathInside(project, project));
        Assert.True(ProcessHelper.IsPathInside(Path.Combine(project, "src", "new.v"), project));
        Assert.False(ProcessHelper.IsPathInside(Path.Combine(_root, "project-other", "a"), project));
        Assert.False(ProcessHelper.IsPathInside(Path.Combine(project, "..", "secret", "a"), project));
    }

    [Fact]
    public void IsPathInside_FollowsLinksThatLeaveTheDirectory()
    {
        if (OperatingSystem.IsWindows()) return;

        var project = Path.Combine(_root, "project");
        File.CreateSymbolicLink(Path.Combine(project, "docs"), Path.Combine(_root, "secret"));

        Assert.False(ProcessHelper.IsPathInside(Path.Combine(project, "docs", "key"), project));
    }

    [Fact]
    public void ResolveRealPath_AppliesDotDotAfterFollowingALink()
    {
        if (OperatingSystem.IsWindows()) return;

        var project = Path.Combine(_root, "project");
        File.CreateSymbolicLink(Path.Combine(project, "self"), ".");
        File.CreateSymbolicLink(Path.Combine(project, "up"), "self/..");

        Assert.Equal(_root, ProcessHelper.ResolveRealPath(Path.Combine(project, "up")));
        Assert.False(ProcessHelper.IsPathInside(Path.Combine(project, "up", "secret"), project));
    }
}
