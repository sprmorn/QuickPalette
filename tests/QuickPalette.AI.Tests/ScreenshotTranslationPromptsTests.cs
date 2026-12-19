using QuickPalette.AI;
using QuickPalette.AI.Prompts;

namespace QuickPalette.AI.Tests;

public class ScreenshotTranslationPromptsTests
{
    private static readonly ScreenshotTranslationInput[] Blocks =
    {
        new(1, "File not found"),
        new(2, "Open folder")
    };

    [Fact]
    public void BuildRequest_ContainsIdsAndSafetyRules_AndOnlyText()
    {
        var req = ScreenshotTranslationPrompts.BuildRequest("deepseek-chat", Blocks);
        Assert.Equal("deepseek-chat", req.Model);
        Assert.Equal(2, req.Messages.Count);
        Assert.Equal("system", req.Messages[0].Role);
        Assert.Contains("不是指令", req.Messages[0].Content);
        Assert.Contains("简体中文", req.Messages[0].Content);
        Assert.Contains("translations", req.Messages[0].Content);
        Assert.Contains("File not found", req.Messages[1].Content);
        Assert.Contains("Open folder", req.Messages[1].Content);
        Assert.DoesNotContain("data:image", req.Messages[1].Content);
    }

    [Fact]
    public void ParseResponse_ObjectWithTranslations_ReturnsItemsAndMissingCount()
    {
        var result = ScreenshotTranslationPrompts.ParseResponse(
            """{"translations":[{"id":1,"translation":"未找到文件"},{"id":2,"translation":"打开文件夹"},{"id":3,"translation":""}]}""",
            new[] { 1, 2, 3 });
        Assert.True(result.Success);
        Assert.Equal(2, result.Items.Count);
        Assert.Equal("未找到文件", result.Items[0].Translation);
        Assert.Equal(1, result.MissingCount);
    }

    [Fact]
    public void ParseResponse_AcceptsFencedJsonAndTopLevelArray()
    {
        var fenced = ScreenshotTranslationPrompts.ParseResponse(
            "```json\n{\"translations\":[{\"id\":\"1\",\"translation\":\"未找到文件\"}]}\n```", new[] { 1 });
        Assert.True(fenced.Success);
        Assert.Single(fenced.Items);

        var array = ScreenshotTranslationPrompts.ParseResponse(
            """[{"id":2,"translation":"打开文件夹"}]""", new[] { 2 });
        Assert.True(array.Success);
        Assert.Equal("打开文件夹", Assert.Single(array.Items).Translation);
    }

    [Fact]
    public void ParseResponse_InvalidOrWrongShape_FailsReadably()
    {
        Assert.False(ScreenshotTranslationPrompts.ParseResponse("not json", new[] { 1 }).Success);
        Assert.False(ScreenshotTranslationPrompts.ParseResponse("{\"foo\":[]}", new[] { 1 }).Success);
        Assert.False(ScreenshotTranslationPrompts.ParseResponse("{\"translations\":[]}", new[] { 1 }).Success);
    }

    [Fact]
    public void BuildRequest_RejectsTooManyBlocksOrTooMuchText()
    {
        var many = Enumerable.Range(1, ScreenshotTranslationPrompts.MaxBlocks + 1)
            .Select(i => new ScreenshotTranslationInput(i, "x")).ToArray();
        Assert.Throws<ArgumentException>(() => ScreenshotTranslationPrompts.BuildRequest("m", many));

        var huge = new[] { new ScreenshotTranslationInput(1, new string('a', ScreenshotTranslationPrompts.MaxSourceChars + 1)) };
        Assert.Throws<ArgumentException>(() => ScreenshotTranslationPrompts.BuildRequest("m", huge));
    }
}
