using QuickPalette.Screenshot.Model;

namespace QuickPalette.Screenshot.Tests;

public class ScreenshotTextBlockBuilderTests
{
    [Fact]
    public void Build_JoinsWrappedLinesIntoOneBlock_AndUnionsBounds()
    {
        var lines = new[]
        {
            new ScreenshotTextLine("This is a long", 10, 10, 200, 20),
            new ScreenshotTextLine("sentence that wraps", 10, 32, 180, 20)
        };

        var blocks = ScreenshotTextBlockBuilder.Build(lines);

        var block = Assert.Single(blocks);
        Assert.Equal(1, block.Id);
        Assert.Equal("This is a long sentence that wraps", block.Text);
        Assert.Equal(new[] { 0, 1 }, block.LineIndexes);
        Assert.Equal(10, block.X);
        Assert.Equal(10, block.Y);
        Assert.Equal(200, block.Width);
        Assert.Equal(42, block.Height);
    }

    [Fact]
    public void Build_DoesNotMergeSideBySideColumns()
    {
        var blocks = ScreenshotTextBlockBuilder.Build(new[]
        {
            new ScreenshotTextLine("Left column", 10, 10, 120, 20),
            new ScreenshotTextLine("Right column", 300, 10, 130, 20)
        });

        Assert.Equal(2, blocks.Count);
        Assert.Contains(blocks, b => b.Text == "Left column");
        Assert.Contains(blocks, b => b.Text == "Right column");
    }

    [Fact]
    public void Build_DoesNotMergeLinesWithLargeVerticalGap()
    {
        var blocks = ScreenshotTextBlockBuilder.Build(new[]
        {
            new ScreenshotTextLine("First paragraph", 10, 10, 200, 20),
            new ScreenshotTextLine("Another label", 10, 100, 200, 20)
        });

        Assert.Equal(2, blocks.Count);
    }

    [Fact]
    public void Build_SkipsDigitsAndPunctuationOnlyLines()
    {
        var blocks = ScreenshotTextBlockBuilder.Build(new[]
        {
            new ScreenshotTextLine("123.45%", 10, 10, 100, 20),
            new ScreenshotTextLine("--- !!!", 10, 32, 100, 20),
            new ScreenshotTextLine("Hello", 10, 54, 60, 20)
        });

        var block = Assert.Single(blocks);
        Assert.Equal("Hello", block.Text);
    }

    [Fact]
    public void Build_JoinsCjkLinesWithoutInsertingSpace()
    {
        var block = Assert.Single(ScreenshotTextBlockBuilder.Build(new[]
        {
            new ScreenshotTextLine("这是一个", 10, 10, 80, 20),
            new ScreenshotTextLine("跨行句子", 10, 32, 80, 20)
        }));

        Assert.Equal("这是一个跨行句子", block.Text);
    }

    [Fact]
    public void Build_BreaksAtCapitalizedNewLine_SoSeparateUiSentencesStaySeparate()
    {
        var blocks = ScreenshotTextBlockBuilder.Build(new[]
        {
            new ScreenshotTextLine("Unable to connect to the server", 40, 100, 600, 52),
            new ScreenshotTextLine("We could not reach the server. Please try again.", 40, 170, 900, 50)
        });

        Assert.Equal(2, blocks.Count);
    }
}
