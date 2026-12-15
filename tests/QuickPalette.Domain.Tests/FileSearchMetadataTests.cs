namespace QuickPalette.Domain.Tests;

using QuickPalette.Domain.Models;
using QuickPalette.Domain.Services;
using Xunit;

/// <summary>FileSearchEngine.SearchMetadata：本地 USN 紧凑索引元数据筛选。</summary>
public class FileSearchMetadataTests
{
    private static FileEntry Entry(
        string name, string path, long frn, long parent, DateTime modified, bool isDir = false) => new()
    {
        Name = name,
        Path = path,
        FileReference = frn,
        ParentReference = parent,
        Modified = modified,
        IsDirectory = isDir
    };

    private static readonly DateTime Dec12 = new(2026, 12, 12, 8, 0, 0, DateTimeKind.Utc);

    private static FileSearchEngine Build()
    {
        var engine = new FileSearchEngine();
        engine.Load(new[]
        {
            Entry("Projects", @"D:\Projects", 200, 5, Dec12, true),
            Entry("Other", @"D:\Other", 300, 5, Dec12, true),
            Entry("report.pdf", @"D:\Projects\report.pdf", 201, 200, Dec12),
            Entry("report-old.pdf", @"D:\Projects\report-old.pdf", 202, 200, Dec12.AddDays(-7)),
            Entry("report-2026.pdf", @"D:\Projects\report-2026.pdf", 203, 200, Dec12.AddDays(-1)),
            Entry("report.docx", @"D:\Projects\report.docx", 204, 200, Dec12),
            Entry("notes.txt", @"D:\Projects\notes.txt", 205, 200, Dec12),
            Entry("report.pdf", @"D:\Other\report.pdf", 301, 300, Dec12.AddDays(-2)),
        }, new[] { @"D:\" });
        return engine;
    }

    [Fact]
    public void FilenameKeywords_AndExtension_AndTime_AreCombined()
    {
        var hits = Build().SearchMetadata(new FileMetadataQuery
        {
            NameKeywords = new[] { "report" },
            Extensions = new[] { ".pdf" },
            ModifiedAfterUtc = new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc)
        }, 20);

        Assert.Equal(3, hits.Count);
        Assert.All(hits, h => Assert.EndsWith(".pdf", h.Entry.Name, StringComparison.OrdinalIgnoreCase));
        Assert.All(hits, h => Assert.Contains("report", h.Entry.Name, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(hits, h => h.Entry.Name == "report-old.pdf");
        Assert.DoesNotContain(hits, h => h.Entry.Name == "report.docx");
        // 文件名恰好等于 report.pdf 的精确命中优先于前缀/子串命中
        Assert.Equal("report.pdf", hits[0].Entry.Name);
    }

    [Fact]
    public void MultipleKeywords_AllMustAppear_AndDirectoriesOnlyWorks()
    {
        var engine = Build();
        var multi = engine.SearchMetadata(new FileMetadataQuery
        {
            NameKeywords = new[] { "report", "2026" }
        }, 20);
        Assert.Single(multi);
        Assert.Equal("report-2026.pdf", multi[0].Entry.Name);

        var dirs = engine.SearchMetadata(new FileMetadataQuery
        {
            NameKeywords = new[] { "project" },
            DirectoriesOnly = true
        }, 20);
        var dir = Assert.Single(dirs);
        Assert.True(dir.Entry.IsDirectory);
        Assert.Equal("Projects", dir.Entry.Name);
    }

    [Fact]
    public void PathContains_UsesLazyParentChainPath()
    {
        var engine = Build();
        var hits = engine.SearchMetadata(new FileMetadataQuery
        {
            PathContains = @"D:\Projects\",
            Extensions = new[] { ".pdf" }
        }, 20);
        Assert.Equal(3, hits.Count); // report.pdf / report-old.pdf / report-2026.pdf
        Assert.All(hits, h => Assert.StartsWith(@"D:\Projects\", h.Entry.Path, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(hits, h => h.Entry.Path.Contains(@"\Other\", StringComparison.OrdinalIgnoreCase));

        // 整个盘符路径匹配时不应触发 GetPath（使用根路径快路径）；结果数量仍正确。
        var allOnDrive = engine.SearchMetadata(new FileMetadataQuery { PathContains = @"D:\" }, 100);
        Assert.Equal(engine.Count, allOnDrive.Count);
    }

    [Fact]
    public void NoFilters_OrInvalidBound_ReturnEmpty()
    {
        var engine = Build();
        Assert.Empty(engine.SearchMetadata(new FileMetadataQuery(), 20));
        Assert.Empty(engine.SearchMetadata(null, 20));
        Assert.Empty(engine.SearchMetadata(new FileMetadataQuery
        {
            Extensions = new[] { ".pdf" },
            ModifiedAfterUtc = Dec12,
            ModifiedBeforeUtc = Dec12
        }, 20));
        Assert.Equal(2, engine.SearchMetadata(new FileMetadataQuery
        {
            Extensions = new[] { "PDF" } // 无点/大写也归一化
        }, 2).Count);
    }
}
