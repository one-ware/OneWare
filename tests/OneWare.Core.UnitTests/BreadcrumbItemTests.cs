using OneWare.Core.ViewModels.Windows;
using Xunit;

namespace OneWare.Core.UnitTests;

public class BreadcrumbItemTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "workspace");

    private static string[] Names(string? file, params string[] projects)
    {
        return BreadcrumbItem.Create(file, projects).Select(x => x.Name).ToArray();
    }

    [Fact]
    public void StartsWithTheProjectFolder()
    {
        var project = Path.Combine(Root, "blinky");

        Assert.Equal(["blinky", "src", "top.vhd"], Names(Path.Combine(project, "src", "top.vhd"), project));
        Assert.Equal(["blinky", "top.vhd"],
            Names(Path.Combine(project, "top.vhd"), project + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void ShowsOnlyTheNameOutsideOfProjects()
    {
        // "blinky2" starts with the project path but is a different folder
        Assert.Equal(["top.vhd"], Names(Path.Combine(Root, "blinky2", "top.vhd"), Path.Combine(Root, "blinky")));
    }

    [Fact]
    public void UsesTheInnermostProject()
    {
        var inner = Path.Combine(Root, "libs", "uart");

        Assert.Equal(["uart", "uart.vhd"], Names(Path.Combine(inner, "uart.vhd"), Root, inner));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void IsEmptyWithoutFile(string? path)
    {
        Assert.Empty(BreadcrumbItem.Create(path, [Root]));
    }

    [Fact]
    public void OnlyTheFirstItemIsMarked()
    {
        Assert.Equal([true, false], BreadcrumbItem.Create(Path.Combine(Root, "a.v"), [Root]).Select(x => x.IsFirst));
    }
}
