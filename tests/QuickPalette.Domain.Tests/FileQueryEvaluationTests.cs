namespace QuickPalette.Domain.Tests;

using QuickPalette.Domain.Models;
using QuickPalette.Domain.Services;
using Xunit;

/// <summary>
/// 文件查询评测集（比零散的单元测试更贴近真实输入）：中文口语、错别字式省略、中英混合、
/// 多条件、模糊/不支持的表达、问题句尾、时段词和日期范围。失败时列出 case 与实际结果。
/// </summary>
public class FileQueryEvaluationTests
{
    private static readonly DateTime Now = new(2026, 12, 15, 19, 0, 0, DateTimeKind.Local);

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["下载"] = @"C:\Users\tester\Downloads",
        ["桌面"] = @"C:\Users\tester\Desktop",
    };

    private static DateTime Utc(DateTime local) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Local), TimeZoneInfo.Local);

    private sealed class Eval
    {
        public required string Query { get; init; }
        public bool Confident { get; init; }
        public bool SizeUnsupported { get; init; }
        public bool CheckQuery { get; init; } = true;
        public string[]? ExactKeywords { get; init; }
        public string[]? RequiredExtensions { get; init; }
        public string? PathContains { get; init; }
        public bool CheckPath { get; init; }
        public bool CheckDirs { get; init; }
        public bool DirectoriesOnly { get; init; }
        public bool CheckTime { get; init; }
        public DateTime? AfterLocal { get; init; }
        public DateTime? BeforeLocal { get; init; }
    }

    private static readonly Eval[] Cases =
    {
        new() { Query = "上周改过的 pdf 报告", Confident = true, ExactKeywords = new[] { "报告" },
            RequiredExtensions = new[] { ".pdf" }, CheckTime = true,
            AfterLocal = new DateTime(2026, 12, 7), BeforeLocal = new DateTime(2026, 12, 14) },
        new() { Query = "昨天下午修改的 PDF 有哪些", Confident = true, ExactKeywords = Array.Empty<string>(),
            RequiredExtensions = new[] { ".pdf" }, CheckTime = true,
            AfterLocal = new DateTime(2026, 12, 14), BeforeLocal = new DateTime(2026, 12, 15) },
        new() { Query = "近7天内修改过的图片", Confident = true, ExactKeywords = Array.Empty<string>(),
            RequiredExtensions = new[] { ".png" }, CheckTime = true, AfterLocal = Now.AddDays(-7) },
        new() { Query = "帮我找一下上个月的压缩包", Confident = true, ExactKeywords = Array.Empty<string>(),
            RequiredExtensions = new[] { ".zip" }, CheckTime = true,
            AfterLocal = new DateTime(2026, 11, 1), BeforeLocal = new DateTime(2026, 12, 1) },
        new() { Query = "上周改过的pdf和word报告", Confident = true, ExactKeywords = new[] { "报告" },
            RequiredExtensions = new[] { ".pdf", ".doc", ".docx" }, CheckTime = true,
            AfterLocal = new DateTime(2026, 12, 7), BeforeLocal = new DateTime(2026, 12, 14) },
        new() { Query = "今年三月的 PPT", Confident = true, ExactKeywords = Array.Empty<string>(),
            RequiredExtensions = new[] { ".ppt", ".pptx" }, CheckTime = true,
            AfterLocal = new DateTime(2026, 3, 1), BeforeLocal = new DateTime(2026, 4, 1) },
        new() { Query = "去年十二月的pdf", Confident = true, ExactKeywords = Array.Empty<string>(),
            RequiredExtensions = new[] { ".pdf" }, CheckTime = true,
            AfterLocal = new DateTime(2025, 12, 1), BeforeLocal = new DateTime(2026, 1, 1) },
        new() { Query = "上上周的日志", Confident = true, ExactKeywords = Array.Empty<string>(),
            RequiredExtensions = new[] { ".log" }, CheckTime = true,
            AfterLocal = new DateTime(2026, 11, 30), BeforeLocal = new DateTime(2026, 12, 7) },
        new() { Query = "上上个月的图片", Confident = true, ExactKeywords = Array.Empty<string>(),
            RequiredExtensions = new[] { ".png" }, CheckTime = true,
            AfterLocal = new DateTime(2026, 10, 1), BeforeLocal = new DateTime(2026, 11, 1) },
        new() { Query = "2026年11月的 Excel 表格", Confident = true, ExactKeywords = Array.Empty<string>(),
            RequiredExtensions = new[] { ".xls", ".xlsx", ".csv" }, CheckTime = true,
            AfterLocal = new DateTime(2026, 11, 1), BeforeLocal = new DateTime(2026, 12, 1) },
        new() { Query = "下载目录里最近一周的安装包", Confident = true, ExactKeywords = Array.Empty<string>(),
            RequiredExtensions = new[] { ".exe", ".msi" }, CheckPath = true,
            PathContains = @"C:\Users\tester\Downloads", CheckTime = true, AfterLocal = Now.AddDays(-7) },
        new() { Query = "下载文件夹里最近的压缩包", Confident = true, ExactKeywords = Array.Empty<string>(),
            RequiredExtensions = new[] { ".zip" }, CheckPath = true, PathContains = @"C:\Users\tester\Downloads" },
        new() { Query = "这个月下载的图片", Confident = true, ExactKeywords = Array.Empty<string>(),
            RequiredExtensions = new[] { ".png" }, CheckPath = true, PathContains = @"C:\Users\tester\Downloads",
            CheckTime = true, AfterLocal = new DateTime(2026, 12, 1), BeforeLocal = new DateTime(2027, 1, 1) },
        new() { Query = "桌面上的 PDF", Confident = true, ExactKeywords = Array.Empty<string>(),
            RequiredExtensions = new[] { ".pdf" }, CheckPath = true, PathContains = @"C:\Users\tester\Desktop" },
        new() { Query = "D盘里的 Markdown 文件", Confident = true, ExactKeywords = Array.Empty<string>(),
            RequiredExtensions = new[] { ".md" }, CheckPath = true, PathContains = @"D:\" },
        new() { Query = "C盘里的日志", Confident = true, ExactKeywords = Array.Empty<string>(),
            RequiredExtensions = new[] { ".log", ".txt" }, CheckPath = true, PathContains = @"C:\" },
        new() { Query = "最近两个月的代码", Confident = true, ExactKeywords = Array.Empty<string>(),
            RequiredExtensions = new[] { ".cs" }, CheckTime = true, AfterLocal = Now.AddMonths(-2) },
        new() { Query = "昨天 10:30 修改的文档", Confident = true, ExactKeywords = Array.Empty<string>(),
            RequiredExtensions = new[] { ".pdf" }, CheckTime = true,
            AfterLocal = new DateTime(2026, 12, 14), BeforeLocal = new DateTime(2026, 12, 15) },
        new() { Query = "过去七天的 txt 日志", Confident = true, ExactKeywords = Array.Empty<string>(),
            RequiredExtensions = new[] { ".txt", ".log" }, CheckTime = true, AfterLocal = Now.AddDays(-7) },
        new() { Query = "上周的pdf报告有哪些", Confident = true, ExactKeywords = new[] { "报告" },
            RequiredExtensions = new[] { ".pdf" }, CheckTime = true,
            AfterLocal = new DateTime(2026, 12, 7), BeforeLocal = new DateTime(2026, 12, 14) },
        new() { Query = "最近 3 天里修改的 PDF 报告", Confident = true, ExactKeywords = new[] { "报告" },
            RequiredExtensions = new[] { ".pdf" }, CheckTime = true, AfterLocal = Now.AddDays(-3) },
        new() { Query = "最新的 PDF", Confident = true, ExactKeywords = Array.Empty<string>(),
            RequiredExtensions = new[] { ".pdf" } },
        new() { Query = "前天修改的 txt", Confident = true, ExactKeywords = Array.Empty<string>(),
            RequiredExtensions = new[] { ".txt" }, CheckTime = true,
            AfterLocal = new DateTime(2026, 12, 13), BeforeLocal = new DateTime(2026, 12, 14) },
        new() { Query = "最近七天内的视频", Confident = true, ExactKeywords = Array.Empty<string>(),
            RequiredExtensions = new[] { ".mp4" }, CheckTime = true, AfterLocal = Now.AddDays(-7) },
        new() { Query = "帮我找一下上周的报告", Confident = true, ExactKeywords = new[] { "报告" },
            CheckTime = true, AfterLocal = new DateTime(2026, 12, 7), BeforeLocal = new DateTime(2026, 12, 14) },
        new() { Query = "关于数据库设计的文档", Confident = false, ExactKeywords = new[] { "数据库设计" },
            RequiredExtensions = new[] { ".pdf" } },
        new() { Query = "帮我找一下数据库设计的文档", Confident = false, ExactKeywords = new[] { "数据库设计" },
            RequiredExtensions = new[] { ".pdf" } },
        new() { Query = "2026-11-01到2026-11-07的pdf", Confident = false, CheckQuery = false },
        new() { Query = "上个月 25 号之后的pdf", Confident = false, CheckQuery = false },
        new() { Query = "大于10MB的安装包", Confident = false, SizeUnsupported = true, CheckQuery = false },
    };

    [Fact]
    public void RealisticQueryEvaluationSet_MatchesExpectedFilters()
    {
        var failures = new List<string>();
        foreach (var expected in Cases)
        {
            var result = FileQueryLocalParser.Parse(expected.Query, Now, Aliases);
            var query = result.Query;
            var problem = new List<string>();
            if (result.Confident != expected.Confident)
                problem.Add($"Confident={result.Confident}, 期望 {expected.Confident}");
            if (result.SizeUnsupported != expected.SizeUnsupported)
                problem.Add($"SizeUnsupported={result.SizeUnsupported}, 期望 {expected.SizeUnsupported}");
            if (expected.CheckQuery && expected.SizeUnsupported is false)
            {
                if (query is null)
                {
                    problem.Add("Query=null");
                }
                else
                {
                    if (expected.ExactKeywords is not null &&
                        !query.NameKeywords.SequenceEqual(expected.ExactKeywords, StringComparer.OrdinalIgnoreCase))
                        problem.Add($"Keywords=[{string.Join(", ", query.NameKeywords)}], 期望 [{string.Join(", ", expected.ExactKeywords)}]");
                    if (expected.RequiredExtensions is not null)
                    {
                        foreach (var ext in expected.RequiredExtensions)
                            if (!query.Extensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                                problem.Add($"缺少扩展名 {ext}（实际 [{string.Join(", ", query.Extensions)}]）");
                    }
                    if (expected.CheckPath && !string.Equals(query.PathContains, expected.PathContains, StringComparison.OrdinalIgnoreCase))
                        problem.Add($"Path={query.PathContains ?? "null"}, 期望 {expected.PathContains ?? "null"}");
                    if (expected.CheckDirs && query.DirectoriesOnly != expected.DirectoriesOnly)
                        problem.Add($"DirectoriesOnly={query.DirectoriesOnly}, 期望 {expected.DirectoriesOnly}");
                    if (expected.CheckTime)
                    {
                        var after = query.ModifiedAfterUtc;
                        var before = query.ModifiedBeforeUtc;
                        var expectedAfter = expected.AfterLocal is { } a ? Utc(a) : (DateTime?)null;
                        var expectedBefore = expected.BeforeLocal is { } b ? Utc(b) : (DateTime?)null;
                        if (after != expectedAfter || before != expectedBefore)
                            problem.Add($"Time=[{after:O}, {before:O}], 期望 [{expectedAfter:O}, {expectedBefore:O}]");
                    }
                }
            }
            if (problem.Count > 0)
                failures.Add($"「{expected.Query}」: {string.Join("；", problem)}");
        }

        Assert.True(failures.Count == 0,
            $"文件查询评测集：{Cases.Length - failures.Count}/{Cases.Length} 通过\n" + string.Join("\n", failures));
    }
}
