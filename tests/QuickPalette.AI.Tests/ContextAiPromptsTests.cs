using QuickPalette.AI.Prompts;

namespace QuickPalette.AI.Tests;

/// <summary>轻量上下文助手：只发送被勾选的上下文，截断显式告知，Markdown 输出要求。</summary>
public class ContextAiPromptsTests
{
    [Fact]
    public void BuildRequest_WithAllContexts_IncludesQuestionAndSelectedContexts()
    {
        var req = ContextAiPrompts.BuildRequest(
            "deepseek-chat", "这个报错怎么排查？",
            "ERROR: database timeout", "Code.exe", "Program.cs - Visual Studio Code", "一段 OCR 文本");

        Assert.Equal("deepseek-chat", req.Model);
        Assert.Equal(2, req.Messages.Count);
        Assert.Equal("system", req.Messages[0].Role);
        Assert.Contains("Markdown", req.Messages[0].Content);
        Assert.Contains("外部数据", req.Messages[0].Content);
        var user = req.Messages[1].Content;
        Assert.Contains("这个报错怎么排查？", user);
        Assert.Contains("ERROR: database timeout", user);
        Assert.Contains("Code.exe", user);
        Assert.Contains("Program.cs - Visual Studio Code", user);
        Assert.Contains("一段 OCR 文本", user);
        Assert.Contains("<<<CONTEXT", user);
    }

    [Fact]
    public void BuildRequest_OmitsUnselectedContexts()
    {
        // 未勾选的上下文由调用方传 null；提示词里不能出现它们。
        var req = ContextAiPrompts.BuildRequest("m", "解释一下", null, "Code.exe", null, null);
        var user = req.Messages[1].Content;

        Assert.Contains("Code.exe", user);
        Assert.DoesNotContain("<<<CLIPBOARD_TEXT", user);
        Assert.DoesNotContain("<<<OCR_TEXT", user);
        Assert.Contains("（无）", ContextAiPrompts.BuildRequest("m", "问题", null, null, null, null).Messages[1].Content);
    }

    [Fact]
    public void BuildRequest_EmptyQuestionIsRejected()
    {
        Assert.Throws<ArgumentException>(() => ContextAiPrompts.BuildRequest("m", "   ", null, null, null, null));
    }

    [Fact]
    public void BuildContextText_TruncatesClipboardAndOcr_AndFlagsTruncated()
    {
        var big = new string('x', ContextAiPrompts.MaxContextChars + 50);
        var text = ContextAiPrompts.BuildContextText(big, "app", "title", "ocr", out var truncated);

        Assert.True(truncated);
        Assert.Contains("已按本机上限截断", text);
        Assert.Contains(new string('x', ContextAiPrompts.MaxContextChars), text);
        Assert.DoesNotContain(new string('x', ContextAiPrompts.MaxContextChars + 1), text);
        Assert.Contains("ocr", text);
        Assert.Contains("title", text);
    }

    [Fact]
    public void ClipQuestion_TruncatesBeyondLimit_AndReportsTruncated()
    {
        var big = new string('问', ContextAiPrompts.MaxQuestionChars + 5);
        var clipped = ContextAiPrompts.ClipQuestion(big, out var truncated);
        Assert.True(truncated);
        Assert.Equal(ContextAiPrompts.MaxQuestionChars, clipped.Length);
        var small = ContextAiPrompts.ClipQuestion("hi", out var notTruncated);
        Assert.Equal("hi", small);
        Assert.False(notTruncated);
    }

    [Fact]
    public void BuildContextText_ReturnsEmpty_WhenNothingSelected()
    {
        var text = ContextAiPrompts.BuildContextText(null, null, null, null, out var truncated);
        Assert.Equal(string.Empty, text);
        Assert.False(truncated);
    }
}
