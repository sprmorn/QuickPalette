using QuickPalette.AI.Prompts;

namespace QuickPalette.AI.Tests;

/// <summary>第四阶段：模型只解析文件元数据筛选 JSON；无可用的 size/content 字段。</summary>
public class FileSearchQueryPromptsTests
{
    [Fact]
    public void BuildRequest_IncludesQuery_CurrentTime_FolderAliases_AndStrictJsonSchema()
    {
        var now = new DateTimeOffset(2026, 12, 15, 19, 30, 0, TimeSpan.FromHours(8));
        var req = FileSearchQueryPrompts.BuildRequest(
            "deepseek-chat", "关于数据库设计的文档", now,
            new Dictionary<string, string> { ["下载"] = @"C:\Users\tester\Downloads" });

        Assert.Equal(2, req.Messages.Count);
        var sys = req.Messages[0].Content;
        var user = req.Messages[1].Content;
        Assert.Contains("仅转换成一个 JSON 对象", sys);
        Assert.Contains("nameKeywords", sys);
        Assert.Contains("extensions", sys);
        Assert.Contains("modifiedAfter", sys);
        Assert.Contains("pathContains", sys);
        Assert.Contains("directoriesOnly", sys);
        Assert.Contains("unsupportedReason", sys);
        Assert.Contains("最多 4 个", sys);
        Assert.Contains("不要求全部出现", sys);
        Assert.Contains("没有文件大小", sys);
        Assert.Contains("不要 Markdown", sys);
        Assert.Contains("2026-12-15 19:30:00 +08:00", sys);
        Assert.Contains("可用目录别名（pathContains 只填别名）：下载", sys);
        Assert.DoesNotContain(@"C:\Users\tester\Downloads", sys);
        Assert.Contains("关于数据库设计的文档", user);
        Assert.Equal(0, req.Temperature);
    }

    [Fact]
    public void BuildRequest_TruncatesLongQuery_AndHandlesNoAliases()
    {
        var req = FileSearchQueryPrompts.BuildRequest(
            "m", new string('长', FileSearchQueryPrompts.MaxQueryChars + 10),
            DateTimeOffset.Now, null);
        var user = req.Messages[1].Content;
        Assert.Contains(new string('长', FileSearchQueryPrompts.MaxQueryChars), user);
        Assert.DoesNotContain(new string('长', FileSearchQueryPrompts.MaxQueryChars + 1), user);
        Assert.DoesNotContain("可用目录别名（pathContains 只填别名）", req.Messages[0].Content);
    }
}
