namespace QuickPalette.Domain.Tests;

using QuickPalette.Domain.Services;
using Xunit;

public class FileQueryJsonParserTests
{
    [Fact]
    public void Parses_ValidJson_WithFences_AndNormalizesExtensionsAndDates()
    {
        var text = "```json\n" +
                   "{\"nameKeywords\":[\"报告\",\"2026\"],\"extensions\":[\"PDF\",\".docx\",\"bad/ext\"]," +
                   "\"modifiedAfter\":\"2026-12-07T00:00:00+08:00\"," +
                   "\"modifiedBefore\":\"2026-12-14T00:00:00+08:00\"," +
                   "\"pathContains\":\"C:\\\\Users\\\\tester\\\\Downloads\",\"directoriesOnly\":false,\"unsupportedReason\":null}\n" +
                   "```";
        var r = FileQueryJsonParser.Parse(text);
        Assert.False(r.Unsupported);
        Assert.Empty(r.Error);
        var q = Assert.IsType<QuickPalette.Domain.Models.FileMetadataQuery>(r.Query);
        Assert.Equal(new[] { "报告", "2026" }, q.NameKeywords);
        Assert.False(q.MatchAllNameKeywords); // 模型返回的是模糊线索，不能要求全部出现
        Assert.Equal(new[] { ".pdf", ".docx" }, q.Extensions);
        Assert.Equal(new DateTime(2026, 12, 6, 16, 0, 0, DateTimeKind.Utc), q.ModifiedAfterUtc);
        Assert.Equal(new DateTime(2026, 12, 13, 16, 0, 0, DateTimeKind.Utc), q.ModifiedBeforeUtc);
        Assert.Equal(@"C:\Users\tester\Downloads", q.PathContains);
    }

    [Fact]
    public void UnsupportedReason_IsReported_AndNoQueryReturned()
    {
        var r = FileQueryJsonParser.Parse("{\"unsupportedReason\":\"当前文件索引不含文件大小\"}");
        Assert.True(r.Unsupported);
        Assert.Null(r.Query);
        Assert.Contains("文件大小", r.Error);
    }

    [Fact]
    public void InvalidJson_ReturnsErrorWithoutThrowing()
    {
        var r = FileQueryJsonParser.Parse("not json");
        Assert.Null(r.Query);
        Assert.NotEmpty(r.Error);
        Assert.False(r.Unsupported);
    }

    [Fact]
    public void NoUsableFilters_ReturnsError()
    {
        var r = FileQueryJsonParser.Parse("{\"nameKeywords\":[],\"extensions\":[],\"directoriesOnly\":false}");
        Assert.Null(r.Query);
        Assert.NotEmpty(r.Error);
    }

    [Fact]
    public void InvalidDate_IsRejectedInsteadOfBroadeningSearch()
    {
        var r = FileQueryJsonParser.Parse("{\"extensions\":[\".pdf\"],\"modifiedAfter\":\"not-a-date\"}");
        Assert.Null(r.Query);
        Assert.Contains("modifiedAfter", r.Error);
    }

    [Fact]
    public void DateWithoutTimezone_IsRejectedByStrictIsoRule()
    {
        var r = FileQueryJsonParser.Parse("{\"extensions\":[\".pdf\"],\"modifiedAfter\":\"2026-12-07T00:00:00\"}");
        Assert.Null(r.Query);
        Assert.Contains("时区", r.Error);
    }

    [Fact]
    public void DuplicateOrUnknownFields_AreRejectedExplicitly()
    {
        var duplicate = FileQueryJsonParser.Parse(
            "{\"extensions\":[\".pdf\"],\"extensions\":[\".docx\"]}");
        Assert.Null(duplicate.Query);
        Assert.Contains("重复字段", duplicate.Error);

        var unknown = FileQueryJsonParser.Parse(
            "{\"extensions\":[\".pdf\"],\"sizeGreaterThan\":1024}");
        Assert.Null(unknown.Query);
        Assert.Contains("不支持的筛选字段", unknown.Error);
    }

    [Fact]
    public void WrongPropertyType_IsRejected()
    {
        var r = FileQueryJsonParser.Parse("{\"extensions\":\".pdf\"}");
        Assert.Null(r.Query);
        Assert.Contains("字符串数组", r.Error);
    }

    [Fact]
    public void ExcessiveNesting_IsRejectedByJsonDepthLimit()
    {
        var deep = new string('[', 20) + new string(']', 20);
        var r = FileQueryJsonParser.Parse("{\"extensions\":" + deep + "}");
        Assert.Null(r.Query);
        Assert.NotEmpty(r.Error);
    }
}
