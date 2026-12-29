using OneWare.MarkdownViewer.Preview;
using Xunit;

namespace OneWare.MarkdownViewer.UnitTests;

public class MarkdownPreviewTests
{
    [Fact]
    public void FindsBlocks()
    {
        const string markdown = """
                                # One **bold**
                                text
                                text

                                ```sh
                                # comment

                                ```
                                Two
                                ===

                                - a

                                - b

                                  more
                                text

                                ---

                                ### [Three](https://one-ware.com) ###
                                #hashtag
                                """;

        Assert.Equal([
            new MarkdownBlock(1, "onebold"), new MarkdownBlock(2), new MarkdownBlock(5), new MarkdownBlock(9, "two"),
            new MarkdownBlock(12), new MarkdownBlock(19), new MarkdownBlock(21, "three"), new MarkdownBlock(22)
        ], MarkdownBlocks.Parse(markdown));
    }

    [Fact]
    public void MatchesHeadingsThatOnlyOneSideHas()
    {
        var source = MarkdownBlocks.Parse("# A\n# Setup\n# B\n# Setup\n# C");

        Assert.Equal([(2, 0), (4, 3), (5, 4)],
            MarkdownBlocks.Match(source, ["Setup", "Other", "Another", "Setup", "C"]));
    }

    [Fact]
    public void MatchesBlocksOfSectionsWithTheSameLength()
    {
        var source = MarkdownBlocks.Parse("intro\n\n# A\n\na\n\nb\n\n# B\n\nc");

        // The section A is shown as three blocks, so only its heading is certain
        Assert.Equal([(1, 0), (3, 1), (9, 5), (11, 6)],
            MarkdownBlocks.Match(source, [null, "A", null, null, null, "B", null]));
    }

    [Fact]
    public void MapsBetweenAnchorsInBothDirections()
    {
        var map = new ScrollMap(1000, 40, [(100, 20), (500, 30), (2000, 200)]);

        Assert.Equal(0, map.ToPreview(0));
        Assert.Equal(10, map.ToPreview(50));
        Assert.Equal(20, map.ToPreview(100));
        Assert.Equal(25, map.ToPreview(300));
        Assert.Equal(40, map.ToPreview(1000));
        Assert.Equal(300, map.ToEditor(25));
        Assert.Equal(1000, map.ToEditor(500));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(800, 300, 300)]
    [InlineData(900, 300, 400)]
    [InlineData(1000, 300, 500)]
    public void AlignsEndOfPanes(double offset, double target, double expected)
    {
        Assert.Equal(expected, ScrollMap.AlignEnd(target, 500, offset, 1000, 200));
    }
}
