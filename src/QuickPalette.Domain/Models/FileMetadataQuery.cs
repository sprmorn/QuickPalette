namespace QuickPalette.Domain.Models;

/// <summary>
/// 第四阶段自然语言找文件的“结构化筛选条件”。只描述 USN 紧凑索引真实拥有的元数据：
/// 文件名、扩展名、修改时间（分钟精度）、目录标志、以及命中后才沿父链拼出的完整路径。
/// 注意：紧凑索引不保存文件大小；本模型刻意没有 Size 字段，不伪造无法可靠回答的过滤条件。
/// </summary>
public sealed record FileMetadataQuery
{
    /// <summary>文件名关键词（不区分大小写）；严格/模糊匹配由 <see cref="MatchAllNameKeywords"/> 决定。</summary>
    public IReadOnlyList<string> NameKeywords { get; init; } = Array.Empty<string>();

    /// <summary>
    /// true = 所有文件名关键词都必须出现在文件名中（手动严格筛选）。
    /// false = 自然语言/模型解析的模糊查询：多个关键词是匹配线索，允许缺一个，命中越多排名越高。
    /// 单关键词不受此开关影响。
    /// </summary>
    public bool MatchAllNameKeywords { get; init; } = true;

    /// <summary>扩展名白名单（含点，小写；如 .pdf）。空 = 不过滤扩展名。</summary>
    public IReadOnlyList<string> Extensions { get; init; } = Array.Empty<string>();

    /// <summary>修改时间下界（含，UTC 分钟精度）。</summary>
    public DateTime? ModifiedAfterUtc { get; init; }

    /// <summary>修改时间上界（不含，UTC 分钟精度）。</summary>
    public DateTime? ModifiedBeforeUtc { get; init; }

    /// <summary>完整路径必须包含的片段（不区分大小写），用于“下载目录”“D盘”等。</summary>
    public string? PathContains { get; init; }

    /// <summary>只返回目录。</summary>
    public bool DirectoriesOnly { get; init; }

    public bool HasAnyFilter =>
        NameKeywords.Count > 0 || Extensions.Count > 0 ||
        ModifiedAfterUtc is not null || ModifiedBeforeUtc is not null ||
        !string.IsNullOrWhiteSpace(PathContains) || DirectoriesOnly;
}
