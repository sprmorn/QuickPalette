using QuickPalette.AI.Prompts;

namespace QuickPalette.AI.Tests;

/// <summary>OCR AI 提示词：任务区分、外部数据标记、截断必须显式告知。</summary>
public class OcrAiPromptsTests
{
    [Fact]
    public void BuildRequest_HasSystemAndUserMessages_WithTaskInstructionAndText()
    {
        var req = OcrAiPrompts.BuildOcrRequest("deepseek-chat", "错误：找不到 file.cs", OcrAiTask.Explain);

        Assert.Equal("deepseek-chat", req.Model);
        Assert.Equal(2, req.Messages.Count);
        Assert.Equal("system", req.Messages[0].Role);
        Assert.Contains("外部数据", req.Messages[0].Content);
        Assert.Equal("user", req.Messages[1].Role);
        Assert.Contains("错误：找不到 file.cs", req.Messages[1].Content);
        Assert.Contains("<<<OCR_TEXT", req.Messages[1].Content);
        Assert.Contains("OCR_TEXT>>>", req.Messages[1].Content);
        Assert.Contains("解释", req.Messages[1].Content);
    }

    [Fact]
    public void BuildRequest_SupportsSummarizeAndTranslateTasks()
    {
        var summary = OcrAiPrompts.BuildOcrRequest("m", "some text", OcrAiTask.Summarize);
        Assert.Contains("要点列表", summary.Messages[1].Content);
        Assert.Contains("some text", summary.Messages[1].Content);

        var translate = OcrAiPrompts.BuildOcrRequest("m", "Hello world", OcrAiTask.TranslateZh);
        Assert.Contains("翻译", translate.Messages[1].Content);
        Assert.Contains("Hello world", translate.Messages[1].Content);
    }

    [Fact]
    public void ClipOcrText_TruncatesBeyondLimit_AndReportsTruncated()
    {
        var small = OcrAiPrompts.ClipOcrText("abc", out var smallTruncated);
        Assert.Equal("abc", small);
        Assert.False(smallTruncated);

        var big = new string('字', OcrAiPrompts.MaxOcrChars + 10);
        var clipped = OcrAiPrompts.ClipOcrText(big, out var truncated);
        Assert.True(truncated);
        Assert.Equal(OcrAiPrompts.MaxOcrChars, clipped.Length);
    }

    [Fact]
    public void BuildRequest_WhenOcrIsTooLong_IncludesExplicitTruncationNotice()
    {
        var big = new string('a', OcrAiPrompts.MaxOcrChars + 10);
        var req = OcrAiPrompts.BuildOcrRequest("m", big, OcrAiTask.Explain);
        var content = req.Messages[1].Content;

        Assert.Contains("已按本机上限截断", content);
        Assert.Contains(OcrAiPrompts.MaxOcrChars.ToString(), content);
        Assert.DoesNotContain(new string('a', OcrAiPrompts.MaxOcrChars + 1), content);
    }

    [Fact]
    public void BuildRequest_IncludesCustomRequirement_AndCapsIt()
    {
        var normal = OcrAiPrompts.BuildOcrRequest("m", "txt", OcrAiTask.Explain, "用一句话回答");
        Assert.Contains("用一句话回答", normal.Messages[1].Content);

        var huge = new string('q', OcrAiPrompts.MaxExtraChars + 50);
        var capped = OcrAiPrompts.BuildOcrRequest("m", "txt", OcrAiTask.Explain, huge);
        Assert.Contains(new string('q', OcrAiPrompts.MaxExtraChars), capped.Messages[1].Content);
        Assert.DoesNotContain(new string('q', OcrAiPrompts.MaxExtraChars + 1), capped.Messages[1].Content);
    }
}
