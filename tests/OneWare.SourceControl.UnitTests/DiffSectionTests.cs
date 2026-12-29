using OneWare.SourceControl.ViewModels;
using Xunit;

namespace OneWare.SourceControl.UnitTests;

public class DiffSectionTests
{
    [Theory]
    [InlineData("@@ -1 +1 @@")]
    [InlineData("@@ -1,1 +1,1 @@")]
    public void ReadsOneLineFiles(string header)
    {
        var section = Assert.Single(CompareGitViewModel.ResolveDiffSections([header, "-old", "+new"]));

        Assert.Single(section.LeftDiff);
        Assert.Single(section.RightDiff);
    }
}
