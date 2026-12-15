using QuickPalette.AI.Prompts;

namespace QuickPalette.AI.Tests;

/// <summary>剪贴板 AI 提示词：三种任务、外部数据标记、显式截断与补充要求上限。</summary>
public class ClipboardAiPromptsTests
{
    [Fact]
    public void BuildRequest_DefaultSummarize_HasSystemAndDelimitedClipboardText()
    {
        var req = ClipboardAiPrompts.BuildRequest("deepseek-chat", "这是一段复制来的日志", ClipboardAiTask.Summarize);

        Assert.Equal("deepseek-chat", req.Model);
        Assert.Equal(2, req.Messages.Count);
        Assert.Equal("system", req.Messages[0].Role);
        Assert.Contains("外部数据", req.Messages[0].Content);
        Assert.Equal("user", req.Messages[1].Role);
        Assert.Contains("这是一段复制来的日志", req.Messages[1].Content);
        Assert.Contains("<<<CLIPBOARD_TEXT", req.Messages[1].Content);
        Assert.Contains("CLIPBOARD_TEXT>>>", req.Messages[1].Content);
        Assert.Contains("总结", req.Messages[1].Content);
    }

    [Fact]
    public void BuildRequest_TranslateAndRewrite_HaveTheirOwnInstructions()
    {
        var translate = ClipboardAiPrompts.BuildRequest("m", "Hello", ClipboardAiTask.TranslateZh);
        Assert.Contains("翻译成简体中文", translate.Messages[1].Content);
        Assert.Contains("Hello", translate.Messages[1].Content);

        var rewrite = ClipboardAiPrompts.BuildRequest("m", "这个句子很啰嗦要改一下", ClipboardAiTask.Rewrite);
        Assert.Contains("改写", rewrite.Messages[1].Content);
        Assert.Contains("这个句子很啰嗦要改一下", rewrite.Messages[1].Content);
    }

    [Fact]
    public void ClipText_TruncatesBeyondLimit_AndReportsTruncated()
    {
        var small = ClipboardAiPrompts.ClipText("abc", out var smallTruncated);
        Assert.Equal("abc", small);
        Assert.False(smallTruncated);

        var big = new string('字', ClipboardAiPrompts.MaxChars + 10);
        var clipped = ClipboardAiPrompts.ClipText(big, out var truncated);
        Assert.True(truncated);
        Assert.Equal(ClipboardAiPrompts.MaxChars, clipped.Length);
    }

    [Fact]
    public void BuildRequest_TooLong_AddsExplicitTruncationNotice()
    {
        var big = new string('a', ClipboardAiPrompts.MaxChars + 10);
        var req = ClipboardAiPrompts.BuildRequest("m", big, ClipboardAiTask.Summarize);

        Assert.Contains("已按本机上限截断", req.Messages[1].Content);
        Assert.Contains(ClipboardAiPrompts.MaxChars.ToString(), req.Messages[1].Content);
        Assert.DoesNotContain(new string('a', ClipboardAiPrompts.MaxChars + 1), req.Messages[1].Content);
    }

    [Fact]
    public void BuildRequest_IncludesCustomRequirement_AndCapsIt()
    {
        var normal = ClipboardAiPrompts.BuildRequest("m", "txt", ClipboardAiTask.Summarize, "列成三个要点");
        Assert.Contains("列成三个要点", normal.Messages[1].Content);

        var huge = new string('q', ClipboardAiPrompts.MaxExtraChars + 50);
        var capped = ClipboardAiPrompts.BuildRequest("m", "txt", ClipboardAiTask.Rewrite, huge);
        Assert.Contains(new string('q', ClipboardAiPrompts.MaxExtraChars), capped.Messages[1].Content);
        Assert.DoesNotContain(new string('q', ClipboardAiPrompts.MaxExtraChars + 1), capped.Messages[1].Content);
    }
}
