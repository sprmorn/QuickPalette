namespace QuickPalette.Domain.Tests;

using QuickPalette.Domain.Services;
using Xunit;

/// <summary>
/// 第四阶段自然语言找文件：本地规则对常用时间/类型/目录/名称的解析。
/// 索引真实仅有文件名/扩展名/修改时间/目录/路径；大小检查明确拒绝。
/// </summary>
public class FileQueryLocalParserTests
{
    private static readonly DateTime Now = new(2026, 12, 15, 19, 0, 0, DateTimeKind.Local);

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["下载"] = @"C:\Users\tester\Downloads",
        ["桌面"] = @"C:\Users\tester\Desktop",
    };

    private static DateTime Utc(DateTime local) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Local), TimeZoneInfo.Local);

    [Fact]
    public void LastWeekPdfReport()
    {
        var r = FileQueryLocalParser.Parse("上周改过的 pdf 报告", Now, Aliases);
        Assert.True(r.Confident);
        Assert.False(r.SizeUnsupported);
        var q = Assert.IsType<QuickPalette.Domain.Models.FileMetadataQuery>(r.Query);
        Assert.Equal(new[] { "报告" }, q.NameKeywords);
        Assert.Equal(new[] { ".pdf" }, q.Extensions);
        Assert.Equal(Utc(new DateTime(2026, 12, 7)), q.ModifiedAfterUtc);
        Assert.Equal(Utc(new DateTime(2026, 12, 14)), q.ModifiedBeforeUtc);
        Assert.Null(q.PathContains);
    }

    [Fact]
    public void RecentThreeDaysDocuments()
    {
        var r = FileQueryLocalParser.Parse("最近三天的文档", Now, Aliases);
        Assert.True(r.Confident);
        var q = Assert.IsType<QuickPalette.Domain.Models.FileMetadataQuery>(r.Query);
        Assert.Equal(Utc(Now.AddDays(-3)), q.ModifiedAfterUtc);
        Assert.Null(q.ModifiedBeforeUtc);
        Assert.Contains(".pdf", q.Extensions);
        Assert.Contains(".docx", q.Extensions);
        Assert.Empty(q.NameKeywords);
    }

    [Fact]
    public void ThisMonthDownloadedImages()
    {
        var r = FileQueryLocalParser.Parse("这个月下载的图片", Now, Aliases);
        Assert.True(r.Confident);
        var q = Assert.IsType<QuickPalette.Domain.Models.FileMetadataQuery>(r.Query);
        Assert.Equal(Utc(new DateTime(2026, 12, 1)), q.ModifiedAfterUtc);
        Assert.Equal(Utc(new DateTime(2027, 1, 1)), q.ModifiedBeforeUtc);
        Assert.Equal(@"C:\Users\tester\Downloads", q.PathContains);
        Assert.Contains(".png", q.Extensions);
        Assert.Empty(q.NameKeywords);
    }

    [Fact]
    public void ThisYearExcel()
    {
        var r = FileQueryLocalParser.Parse("今年的 Excel", Now, Aliases);
        Assert.True(r.Confident);
        var q = Assert.IsType<QuickPalette.Domain.Models.FileMetadataQuery>(r.Query);
        Assert.Equal(Utc(new DateTime(2026, 1, 1)), q.ModifiedAfterUtc);
        Assert.Equal(Utc(new DateTime(2027, 1, 1)), q.ModifiedBeforeUtc);
        Assert.Contains(".xlsx", q.Extensions);
        Assert.Contains(".xls", q.Extensions);
        Assert.Contains(".csv", q.Extensions);
    }

    [Fact]
    public void LastMonthArchives()
    {
        var r = FileQueryLocalParser.Parse("上个月的压缩包", Now, Aliases);
        Assert.True(r.Confident);
        var q = Assert.IsType<QuickPalette.Domain.Models.FileMetadataQuery>(r.Query);
        Assert.Equal(Utc(new DateTime(2026, 11, 1)), q.ModifiedAfterUtc);
        Assert.Equal(Utc(new DateTime(2026, 12, 1)), q.ModifiedBeforeUtc);
        Assert.Contains(".zip", q.Extensions);
        Assert.Contains(".7z", q.Extensions);
    }

    [Fact]
    public void YesterdayTxt()
    {
        var r = FileQueryLocalParser.Parse("昨天的 txt", Now, Aliases);
        Assert.True(r.Confident);
        var q = Assert.IsType<QuickPalette.Domain.Models.FileMetadataQuery>(r.Query);
        Assert.Equal(Utc(new DateTime(2026, 12, 14)), q.ModifiedAfterUtc);
        Assert.Equal(Utc(new DateTime(2026, 12, 15)), q.ModifiedBeforeUtc);
        Assert.Equal(new[] { ".txt" }, q.Extensions);
    }

    [Fact]
    public void DownloadFolderLastWeekInstallers()
    {
        var r = FileQueryLocalParser.Parse("下载目录里最近一周的安装包", Now, Aliases);
        Assert.True(r.Confident);
        var q = Assert.IsType<QuickPalette.Domain.Models.FileMetadataQuery>(r.Query);
        Assert.Equal(@"C:\Users\tester\Downloads", q.PathContains);
        Assert.Equal(Utc(Now.AddDays(-7)), q.ModifiedAfterUtc);
        Assert.Contains(".exe", q.Extensions);
        Assert.Contains(".msi", q.Extensions);
        Assert.Empty(q.NameKeywords);
    }

    [Fact]
    public void NovemberPpt()
    {
        var r = FileQueryLocalParser.Parse("2026年11月的 PPT", Now, Aliases);
        Assert.True(r.Confident);
        var q = Assert.IsType<QuickPalette.Domain.Models.FileMetadataQuery>(r.Query);
        Assert.Equal(Utc(new DateTime(2026, 11, 1)), q.ModifiedAfterUtc);
        Assert.Equal(Utc(new DateTime(2026, 12, 1)), q.ModifiedBeforeUtc);
        Assert.Equal(new[] { ".ppt", ".pptx" }, q.Extensions);
    }

    [Fact]
    public void RecentTwoDaysPngScreenshots()
    {
        var r = FileQueryLocalParser.Parse("最近两天内的 PNG 截图", Now, Aliases);
        Assert.True(r.Confident);
        var q = Assert.IsType<QuickPalette.Domain.Models.FileMetadataQuery>(r.Query);
        Assert.Equal(Utc(Now.AddDays(-2)), q.ModifiedAfterUtc);
        Assert.Equal(new[] { ".png" }, q.Extensions);
        Assert.Equal(new[] { "截图" }, q.NameKeywords);
    }

    [Fact]
    public void ThisMonthModifiedCode()
    {
        var r = FileQueryLocalParser.Parse("本月修改的代码", Now, Aliases);
        Assert.True(r.Confident);
        var q = Assert.IsType<QuickPalette.Domain.Models.FileMetadataQuery>(r.Query);
        Assert.Equal(Utc(new DateTime(2026, 12, 1)), q.ModifiedAfterUtc);
        Assert.Contains(".cs", q.Extensions);
        Assert.Empty(q.NameKeywords);
    }

    [Fact]
    public void RecentTwoMonthsMarkdown()
    {
        var r = FileQueryLocalParser.Parse("最近两个月改过的 Markdown", Now, Aliases);
        Assert.True(r.Confident);
        var q = Assert.IsType<QuickPalette.Domain.Models.FileMetadataQuery>(r.Query);
        Assert.Equal(Utc(Now.AddMonths(-2)), q.ModifiedAfterUtc);
        Assert.Contains(".md", q.Extensions);
        Assert.Empty(q.NameKeywords);
    }

    [Fact]
    public void DDriveLogs()
    {
        var r = FileQueryLocalParser.Parse("D盘的日志", Now, Aliases);
        Assert.True(r.Confident);
        var q = Assert.IsType<QuickPalette.Domain.Models.FileMetadataQuery>(r.Query);
        Assert.Equal(@"D:\", q.PathContains);
        Assert.Contains(".log", q.Extensions);
        Assert.Contains(".txt", q.Extensions);
        Assert.Empty(q.NameKeywords);
    }

    [Fact]
    public void FoldersOnly()
    {
        var r = FileQueryLocalParser.Parse("项目文件夹", Now, Aliases);
        Assert.True(r.Confident);
        var q = Assert.IsType<QuickPalette.Domain.Models.FileMetadataQuery>(r.Query);
        Assert.True(q.DirectoriesOnly);
        Assert.Equal(new[] { "项目" }, q.NameKeywords);
    }

    [Fact]
    public void SizeRequest_IsExplicitlyUnsupported()
    {
        var r = FileQueryLocalParser.Parse("大于10MB的安装包", Now, Aliases);
        Assert.True(r.SizeUnsupported);
        Assert.Null(r.Query);
    }

    [Fact]
    public void ContentIntent_IsNotConfident_AndLeavesForModel()
    {
        // “关于…的文档”是内容意图，不能离线当成“最近修改的文档类型”直接给结果。
        var r = FileQueryLocalParser.Parse("关于数据库设计的文档", Now, Aliases);
        Assert.False(r.Confident);
        var q = Assert.IsType<QuickPalette.Domain.Models.FileMetadataQuery>(r.Query);
        Assert.Contains(".pdf", q.Extensions);
        Assert.Contains("数据库设计", q.NameKeywords);
    }

    [Fact]
    public void KeywordOnly_IsLeftForModel_ButStillUsableAsFallback()
    {
        var r = FileQueryLocalParser.Parse("报告", Now, Aliases);
        Assert.False(r.Confident);
        var q = Assert.IsType<QuickPalette.Domain.Models.FileMetadataQuery>(r.Query);
        Assert.Equal(new[] { "报告" }, q.NameKeywords);
    }
}
