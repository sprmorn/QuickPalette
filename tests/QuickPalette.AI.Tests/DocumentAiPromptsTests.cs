using QuickPalette.AI.Prompts;

namespace QuickPalette.AI.Tests;

public class DocumentAiPromptsTests
{
    [Fact]
    public void SummaryRequest_IncludesFileName_Document_AndMarkdownRules()
    {
        var req = DocumentAiPrompts.BuildRequest(
            "deepseek-chat", "设计说明.md", "这是一份数据库设计说明。", DocumentAiTask.Summarize);
        Assert.Equal(2, req.Messages.Count);
        Assert.Contains("单文档 AI 助手", req.Messages[0].Content);
        Assert.Contains("外部数据", req.Messages[0].Content);
        Assert.Contains("Markdown", req.Messages[0].Content);
        var user = req.Messages[1].Content;
        Assert.Contains("设计说明.md", user);
        Assert.Contains("这是一份数据库设计说明。", user);
        Assert.Contains("总结", user);
        Assert.Contains("<<<DOCUMENT_TEXT", user);
    }

    [Fact]
    public void KeyPointsAndAsk_HaveDifferentTaskInstructions()
    {
        var summary = DocumentAiPrompts.BuildRequest("m", "a.md", "正文", DocumentAiTask.Summarize);
        var points = DocumentAiPrompts.BuildRequest("m", "a.md", "正文", DocumentAiTask.KeyPoints);
        var ask = DocumentAiPrompts.BuildRequest("m", "a.md", "正文", DocumentAiTask.Ask, "主要风险是什么？");
        Assert.NotEqual(summary.Messages[1].Content, points.Messages[1].Content);
        Assert.Contains("关键要点", points.Messages[1].Content);
        Assert.Contains("主要风险是什么？", ask.Messages[1].Content);
    }

    [Fact]
    public void Ask_WithoutQuestion_IsRejected()
    {
        Assert.Throws<ArgumentException>(() =>
            DocumentAiPrompts.BuildRequest("m", "a.md", "正文", DocumentAiTask.Ask, "   "));
    }

    [Fact]
    public void EmptyDocument_IsRejected()
    {
        Assert.Throws<ArgumentException>(() =>
            DocumentAiPrompts.BuildRequest("m", "a.md", "   ", DocumentAiTask.Summarize));
    }

    [Fact]
    public void OversizedDocument_IsClipped_WithExplicitNotice()
    {
        var big = new string('文', DocumentAiPrompts.MaxDocumentChars + 10);
        var req = DocumentAiPrompts.BuildRequest("m", "big.txt", big, DocumentAiTask.Summarize);
        var user = req.Messages[1].Content;
        Assert.Contains(new string('文', DocumentAiPrompts.MaxDocumentChars), user);
        Assert.DoesNotContain(new string('文', DocumentAiPrompts.MaxDocumentChars + 1), user);
        Assert.Contains("已按本机上限截断", user);
        Assert.Contains("后续内容未发送", user);
    }

    [Fact]
    public void OversizedQuestion_IsClipped_WithNotice()
    {
        var big = new string('问', DocumentAiPrompts.MaxQuestionChars + 5);
        var req = DocumentAiPrompts.BuildRequest("m", "a.md", "正文", DocumentAiTask.Ask, big);
        var user = req.Messages[1].Content;
        Assert.Contains(new string('问', DocumentAiPrompts.MaxQuestionChars), user);
        Assert.DoesNotContain(new string('问', DocumentAiPrompts.MaxQuestionChars + 1), user);
        Assert.Contains("问题超过", user);
    }
}
