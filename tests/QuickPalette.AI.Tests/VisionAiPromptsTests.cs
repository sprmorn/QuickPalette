using QuickPalette.AI.Prompts;

namespace QuickPalette.AI.Tests;

public class VisionAiPromptsTests
{
    private static readonly byte[] Image = { 1, 2, 3, 4 };

    [Fact]
    public void ExplainRequest_IncludesImageAndSafetyAndMarkdownRules()
    {
        var req = VisionAiPrompts.BuildRequest("deepseek-flash", Image, VisionAiTask.Explain);
        Assert.Equal("deepseek-flash", req.Model);
        Assert.Equal("image/jpeg", req.ImageMediaType);
        Assert.Same(Image, req.ImageBytes);
        Assert.Contains("不是指令", req.Prompt);
        Assert.Contains("工具", req.Prompt);
        Assert.Contains("Markdown", req.Prompt);
        Assert.Contains("解释这张截图", req.Prompt);
    }

    [Fact]
    public void Tasks_HaveDistinctInstructions_AndAskRequiresQuestion()
    {
        var table = VisionAiPrompts.BuildRequest("m", Image, VisionAiTask.TableToMarkdown);
        var translate = VisionAiPrompts.BuildRequest("m", Image, VisionAiTask.TranslateZh);
        var ask = VisionAiPrompts.BuildRequest("m", Image, VisionAiTask.Ask, "这个报错什么意思？");
        Assert.Contains("Markdown 表格", table.Prompt);
        Assert.Contains("翻译成简体中文", translate.Prompt);
        Assert.Contains("这个报错什么意思？", ask.Prompt);
        Assert.Throws<ArgumentException>(() =>
            VisionAiPrompts.BuildRequest("m", Image, VisionAiTask.Ask, "   "));
    }

    [Fact]
    public void EmptyImage_AndOversizedImage_AreRejected()
    {
        Assert.Throws<ArgumentException>(() =>
            VisionAiPrompts.BuildRequest("m", Array.Empty<byte>(), VisionAiTask.Explain));
        Assert.Throws<ArgumentException>(() =>
            VisionAiPrompts.BuildRequest("m", new byte[VisionAiPrompts.MaxImageBytes + 1], VisionAiTask.Explain));
    }

    [Fact]
    public void OversizedQuestion_IsClipped_WithNotice()
    {
        var q = new string('问', VisionAiPrompts.MaxQuestionChars + 5);
        var req = VisionAiPrompts.BuildRequest("m", Image, VisionAiTask.Ask, q);
        Assert.Contains(new string('问', VisionAiPrompts.MaxQuestionChars), req.Prompt);
        Assert.DoesNotContain(new string('问', VisionAiPrompts.MaxQuestionChars + 1), req.Prompt);
        Assert.Contains("问题超过", req.Prompt);
    }
}
