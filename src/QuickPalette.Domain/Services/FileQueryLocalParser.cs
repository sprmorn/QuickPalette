namespace QuickPalette.Domain.Services;

using System.Globalization;
using System.Text.RegularExpressions;
using QuickPalette.Domain.Models;

/// <summary>本地规则解析结果。</summary>
/// <param name="Query">能识别出的结构化查询；null = 连文件名关键词都没有。</param>
/// <param name="Confident">true = 常用时间/目录/纯类型规则可离线直接使用；false = 建议交给模型理解。</param>
/// <param name="SizeUnsupported">查询要求按文件大小筛选；USN 紧凑索引不含大小，不能回答。</param>
public sealed record LocalFileQueryParseResult(
    FileMetadataQuery? Query,
    bool Confident,
    bool SizeUnsupported);

/// <summary>
/// 第四阶段“自然语言找文件”的本地规则解析（无网络、确定性）：
/// 常用时间短语（今天/昨天/上周/上个月/最近 N 天/年月日）、类型词（pdf、图片、文档、代码、压缩包…）、
/// 目录/盘符（下载目录、桌面、D盘）和剩余的文件名关键词。
/// 只产出 USN 紧凑索引真实支持的元数据；文件大小检查明确返回不支持。
/// </summary>
public static class FileQueryLocalParser
{
    private static readonly Regex SizePattern = new(
        @"(?:文件)?大小|\d+(?:\.\d+)?\s*(?:KB|MB|GB|TB|字节|兆|吉)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex FillerPattern = new(
        "帮我找一下|帮我找|帮我|帮忙|找一下|找找|查找|搜索一下|搜索|查一下|找|查|看一下|看看|显示|列出|给我|" +
        "关于|有关|以及|或者|里面|里的|中的|上的|里的|中的|的|了|吗|呢|吧|请|麻烦|一下|一些|那个|这个|那些|这些|" +
        "有哪些|有哪几个|有哪几种|哪几个|哪些|哪个|什么|有没有|" +
        "上午|下午|中午|晚上|凌晨|早上|傍晚|夜里|夜间|左右|大约|差不多|" +
        "之前|以前|最近|最新版|最新|改过的|修改过的|编辑过的|保存过的|创建过的|新建过的|更新过的|打开过的|看过的|用过的|" +
        "改过|修改过|编辑过|保存过|创建过|新建过|更新过|打开过|看过|用过|修改|编辑|保存|创建|新建|更新|" +
        "以内|之内|文件|东西|和|与|及(?=的|[\\s，,。]|$)|中的",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex CleanupPattern = new(@"[^\p{L}\p{N}_\-\.]+", RegexOptions.Compiled);

    private static readonly Regex ContentIntentPattern = new(
        "内容|正文|包含|含有|里写|里面写|讲了什么|写了什么|主题|关于.{1,}的",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ClockTimePattern = new(
        @"(?<!\d)\d{1,2}[:：]\d{2}(?::\d{2})?(?!\d)|\d{1,2}点(?:\d{1,2}分?)?",
        RegexOptions.Compiled);

    private static readonly Regex RangeIntentPattern = new(
        @"(?:到|至|~|～|—|–)\s*(?:\d{4}\s*[-/年]|\d{1,2}\s*[月日]|今年|去年|本周|这周|上周|本月|上个月|明年)|" +
        @"(?:之前|以前|之后|以后|以上|以下|之间|期间)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly (string Term, string[] Extensions)[] TypeRules =
    {
        ("可执行文件", new[] { ".exe", ".msi", ".bat", ".cmd" }),
        ("压缩文件", new[] { ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz" }),
        ("压缩包", new[] { ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz" }),
        ("安装程序", new[] { ".exe", ".msi" }),
        ("安装包", new[] { ".exe", ".msi" }),
        ("演示文稿", new[] { ".ppt", ".pptx" }),
        ("幻灯片", new[] { ".ppt", ".pptx" }),
        ("快捷方式", new[] { ".lnk", ".url" }),
        ("电子书", new[] { ".pdf", ".epub", ".mobi", ".azw3", ".txt" }),
        ("powerpoint", new[] { ".ppt", ".pptx" }),
        ("markdown", new[] { ".md", ".markdown" }),
        ("excel", new[] { ".xls", ".xlsx", ".csv" }),
        ("word", new[] { ".doc", ".docx" }),
        ("表格", new[] { ".xls", ".xlsx", ".csv" }),
        ("图片", new[] { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".svg", ".tif", ".tiff", ".heic" }),
        ("照片", new[] { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".heic" }),
        ("图像", new[] { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".svg", ".tif", ".tiff", ".heic" }),
        ("视频", new[] { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm", ".m4v" }),
        ("影片", new[] { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm", ".m4v" }),
        ("音频", new[] { ".mp3", ".wav", ".flac", ".aac", ".m4a", ".ogg", ".wma" }),
        ("音乐", new[] { ".mp3", ".wav", ".flac", ".aac", ".m4a", ".ogg", ".wma" }),
        ("文档", new[] { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".md", ".csv", ".rtf", ".odt", ".ods", ".odp" }),
        ("源码", new[] { ".cs", ".js", ".ts", ".tsx", ".jsx", ".py", ".java", ".go", ".rs", ".c", ".h", ".cpp", ".hpp", ".json", ".xml", ".html", ".css", ".yml", ".yaml", ".sql" }),
        ("代码", new[] { ".cs", ".js", ".ts", ".tsx", ".jsx", ".py", ".java", ".go", ".rs", ".c", ".h", ".cpp", ".hpp", ".json", ".xml", ".html", ".css", ".yml", ".yaml", ".sql" }),
        ("网页", new[] { ".html", ".htm", ".mht" }),
        ("日志", new[] { ".log", ".txt" }),
        ("文本", new[] { ".txt", ".md", ".log", ".csv" }),
        ("pdf", new[] { ".pdf" }),
        ("docx", new[] { ".docx" }),
        ("doc", new[] { ".doc", ".docx" }),
        ("xlsx", new[] { ".xlsx" }),
        ("xls", new[] { ".xls", ".xlsx" }),
        ("pptx", new[] { ".pptx" }),
        ("ppt", new[] { ".ppt", ".pptx" }),
        ("markdown", new[] { ".md", ".markdown" }),
        ("md", new[] { ".md" }),
        ("txt", new[] { ".txt" }),
        ("csv", new[] { ".csv" }),
        ("json", new[] { ".json" }),
        ("zip", new[] { ".zip" }),
        ("rar", new[] { ".rar" }),
        ("7z", new[] { ".7z" }),
        ("exe", new[] { ".exe" }),
        ("msi", new[] { ".msi" }),
        ("png", new[] { ".png" }),
        ("jpg", new[] { ".jpg", ".jpeg" }),
        ("jpeg", new[] { ".jpeg" }),
        ("gif", new[] { ".gif" }),
        ("webp", new[] { ".webp" }),
        ("svg", new[] { ".svg" }),
        ("mp4", new[] { ".mp4" }),
        ("mp3", new[] { ".mp3" }),
        ("log", new[] { ".log" }),
        ("xml", new[] { ".xml" }),
        ("yml", new[] { ".yml" }),
        ("yaml", new[] { ".yaml" }),
    };

    /// <summary>
    /// 解析一条自然语言查询。
    /// folderAliases 是“下载→C:\Users\…\Downloads”这类由 App 传入的真实目录；
    /// 解析器只使用传入的别名，不自己猜系统目录。
    /// </summary>
    public static LocalFileQueryParseResult Parse(
        string? text,
        DateTime nowLocal,
        IReadOnlyDictionary<string, string>? folderAliases = null)
    {
        var remaining = (text ?? string.Empty).Trim();
        var original = remaining;
        if (remaining.Length == 0) return new LocalFileQueryParseResult(null, false, false);
        if (SizePattern.IsMatch(remaining)) return new LocalFileQueryParseResult(null, false, true);

        var now = nowLocal.Kind == DateTimeKind.Utc
            ? nowLocal.ToLocalTime()
            : DateTime.SpecifyKind(nowLocal, DateTimeKind.Local);
        var today = now.Date;

        DateTime? afterUtc = null;
        DateTime? beforeUtc = null;
        string? pathContains = null;
        var directoriesOnly = false;

        // 1. 常用时间短语（最长/最具体的先匹配）
        if (TryTakeTime(ref remaining, now, out var a, out var b))
        {
            afterUtc = a;
            beforeUtc = b;
        }

        // 2. 目录：真实文件夹别名 / 盘符
        foreach (var alias in (folderAliases ?? new Dictionary<string, string>())
                     .OrderByDescending(kv => kv.Key.Length))
        {
            if (string.IsNullOrWhiteSpace(alias.Key) || string.IsNullOrWhiteSpace(alias.Value)) continue;
            var pattern = Regex.Escape(alias.Key.Trim()) + @"\s*(?:目录|文件夹|里面|里|上面|上|中|的)(?:里面|里|中|的)?";
            var m = Regex.Match(remaining, pattern, RegexOptions.IgnoreCase);
            if (!m.Success) continue;
            pathContains = alias.Value.Trim();
            remaining = remaining.Remove(m.Index, m.Length);
            break;
        }

        if (pathContains is null)
        {
            var drive = Regex.Match(remaining, @"(?<d>[A-Za-z])\s*盘", RegexOptions.IgnoreCase);
            if (drive.Success)
            {
                pathContains = drive.Groups["d"].Value.ToUpperInvariant() + @":\";
                remaining = remaining.Remove(drive.Index, drive.Length);
            }
        }

        // 3. 类型词/扩展名（可以多个，例如“pdf 和 word”）
        var extensions = ExtractExtensions(ref remaining);

        // 4. 文件夹/目录
        var dirMatch = Regex.Match(remaining, "文件夹|目录|folder|directory", RegexOptions.IgnoreCase);
        if (dirMatch.Success)
        {
            directoriesOnly = true;
            remaining = remaining.Remove(dirMatch.Index, dirMatch.Length);
        }

        // 5. 剩余作为文件名关键词；去掉口语填充词后按空白/标点切分
        remaining = ClockTimePattern.Replace(remaining, " ");
        remaining = FillerPattern.Replace(remaining, " ");
        remaining = CleanupPattern.Replace(remaining, " ").Trim();
        var keywords = remaining
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(k => k.Trim(' ', '.', '-', '_'))
            .Where(k => k.Length is > 0 and <= 60)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(6)
            .ToList();

        var query = new FileMetadataQuery
        {
            NameKeywords = keywords,
            // 自然语言查询往往有模糊/描述性词，不能把每个词都当硬条件。
            MatchAllNameKeywords = false,
            Extensions = extensions,
            ModifiedAfterUtc = afterUtc,
            ModifiedBeforeUtc = beforeUtc,
            PathContains = pathContains,
            DirectoriesOnly = directoriesOnly
        };

        if (!query.HasAnyFilter) return new LocalFileQueryParseResult(null, false, false);

        var hasTime = afterUtc is not null || beforeUtc is not null;
        var hasFolder = pathContains is not null || directoriesOnly;
        var confident = !ContentIntentPattern.IsMatch(original) &&
                        !RangeIntentPattern.IsMatch(original) &&
                        (hasTime || hasFolder || (extensions.Count > 0 && keywords.Count == 0));
        return new LocalFileQueryParseResult(query, confident, false);
    }

    private static List<string> ExtractExtensions(ref string remaining)
    {
        var found = new List<string>();
        while (true)
        {
            Match? best = null;
            string[]? bestExt = null;
            var bestIndex = int.MaxValue;
            var bestLength = 0;
            foreach (var (term, exts) in TypeRules)
            {
                var pattern = Regex.IsMatch(term, "^[A-Za-z0-9]+$")
                    ? $"(?<![A-Za-z0-9]){Regex.Escape(term)}(?![A-Za-z0-9])"
                    : Regex.Escape(term);
                var m = Regex.Match(remaining, pattern, RegexOptions.IgnoreCase);
                if (!m.Success) continue;
                if (m.Index < bestIndex || (m.Index == bestIndex && m.Length > bestLength))
                {
                    best = m;
                    bestExt = exts;
                    bestIndex = m.Index;
                    bestLength = m.Length;
                }
            }
            if (best is null || bestExt is null) break;
            foreach (var ext in bestExt)
            {
                if (!found.Contains(ext, StringComparer.OrdinalIgnoreCase)) found.Add(ext);
            }
            remaining = remaining.Remove(best.Index, best.Length);
        }
        return found;
    }

    private static bool TryTakeTime(
        ref string text, DateTime now, out DateTime? afterUtc, out DateTime? beforeUtc)
    {
        afterUtc = null;
        beforeUtc = null;
        var today = now.Date;

        // 2026年12月5日 / 2026-12-5 / 2026/12/5
        Match m = Regex.Match(text, @"(?<y>\d{4})\s*年\s*(?<m>\d{1,2})\s*月\s*(?<d>\d{1,2})\s*日?");
        if (!m.Success) m = Regex.Match(text, @"(?<y>\d{4})[-/](?<m>\d{1,2})[-/](?<d>\d{1,2})");
        if (m.Success && TryDate(m, out var day))
        {
            SetUtcRange(day, day.AddDays(1), out afterUtc, out beforeUtc);
            text = text.Remove(m.Index, m.Length);
            return true;
        }

        // 2026年12月 / 2026年12月份
        m = Regex.Match(text, @"(?<y>\d{4})\s*年\s*(?<m>\d{1,2})\s*月份?");
        if (m.Success && TryYearMonth(m, out var parsedMonthStart))
        {
            SetUtcRange(parsedMonthStart, parsedMonthStart.AddMonths(1), out afterUtc, out beforeUtc);
            text = text.Remove(m.Index, m.Length);
            return true;
        }

        // 2026年
        m = Regex.Match(text, @"(?<y>\d{4})\s*年度?");
        if (m.Success && int.TryParse(m.Groups["y"].Value, out var year) && year is >= 1900 and <= 2200)
        {
            var start = new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Local);
            SetUtcRange(start, start.AddYears(1), out afterUtc, out beforeUtc);
            text = text.Remove(m.Index, m.Length);
            return true;
        }

        // 今年三月 / 去年12月
        m = Regex.Match(text, @"(?<base>今年|本年|本年度|去年)\s*(?<mo>\d{1,2}|[一二三四五六七八九十]{1,3})\s*月份?");
        if (m.Success && TryMonthNumber(m.Groups["mo"].Value, out var relativeMonth))
        {
            var relYear = today.Year - (m.Groups["base"].Value == "去年" ? 1 : 0);
            var start = new DateTime(relYear, relativeMonth, 1, 0, 0, 0, DateTimeKind.Local);
            SetUtcRange(start, start.AddMonths(1), out afterUtc, out beforeUtc);
            text = text.Remove(m.Index, m.Length);
            return true;
        }

        // 最近 N 天/周/个月/小时
        m = Regex.Match(text, @"(?:最近|近|过去)\s*(?<n>\d+|[一二两三四五六七八九十]+)\s*(?<u>个小时|小时|天|日|周|个星期|星期|个月|月)\s*(?:以内|之内|里面|内|里)?");
        if (m.Success && TryNumber(m.Groups["n"].Value, out var count) && count > 0 && count <= 3650)
        {
            var unit = m.Groups["u"].Value;
            var since = unit switch
            {
                "个小时" or "小时" => now.AddHours(-count),
                "周" or "个星期" or "星期" => now.AddDays(-7 * count),
                "个月" or "月" => now.AddMonths(-count),
                _ => now.AddDays(-count)
            };
            afterUtc = ToUtc(since);
            beforeUtc = null;
            text = text.Remove(m.Index, m.Length);
            return true;
        }

        // 今天 / 昨天 / 前天
        foreach (var (term, start) in new[]
                 {
                     ("今天", today),
                     ("今日", today),
                     ("昨天", today.AddDays(-1)),
                     ("昨日", today.AddDays(-1)),
                     ("前天", today.AddDays(-2))
                 })
        {
            var idx = text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) continue;
            SetUtcRange(start, start.AddDays(1), out afterUtc, out beforeUtc);
            text = text.Remove(idx, term.Length);
            return true;
        }

        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        // 上周 / 本周
        m = Regex.Match(text, "上上周|上上个星期|上上星期");
        if (m.Success)
        {
            SetUtcRange(monday.AddDays(-14), monday.AddDays(-7), out afterUtc, out beforeUtc);
            text = text.Remove(m.Index, m.Length);
            return true;
        }
        m = Regex.Match(text, "上周|上个星期|上个周|上星期");
        if (m.Success)
        {
            SetUtcRange(monday.AddDays(-7), monday, out afterUtc, out beforeUtc);
            text = text.Remove(m.Index, m.Length);
            return true;
        }
        m = Regex.Match(text, "本周|这周|这个星期|这星期|本星期");
        if (m.Success)
        {
            SetUtcRange(monday, monday.AddDays(7), out afterUtc, out beforeUtc);
            text = text.Remove(m.Index, m.Length);
            return true;
        }

        // 本月 / 上个月
        var monthStart = new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Local);
        m = Regex.Match(text, "上上个月|上上月");
        if (m.Success)
        {
            SetUtcRange(monthStart.AddMonths(-2), monthStart.AddMonths(-1), out afterUtc, out beforeUtc);
            text = text.Remove(m.Index, m.Length);
            return true;
        }
        m = Regex.Match(text, "上个月|上月|上个?月");
        if (m.Success)
        {
            SetUtcRange(monthStart.AddMonths(-1), monthStart, out afterUtc, out beforeUtc);
            text = text.Remove(m.Index, m.Length);
            return true;
        }
        m = Regex.Match(text, "这个月|本月|这月");
        if (m.Success)
        {
            SetUtcRange(monthStart, monthStart.AddMonths(1), out afterUtc, out beforeUtc);
            text = text.Remove(m.Index, m.Length);
            return true;
        }

        // 今年 / 去年
        m = Regex.Match(text, "今年|本年");
        if (m.Success)
        {
            var start = new DateTime(today.Year, 1, 1, 0, 0, 0, DateTimeKind.Local);
            SetUtcRange(start, start.AddYears(1), out afterUtc, out beforeUtc);
            text = text.Remove(m.Index, m.Length);
            return true;
        }
        m = Regex.Match(text, "去年");
        if (m.Success)
        {
            var start = new DateTime(today.Year - 1, 1, 1, 0, 0, 0, DateTimeKind.Local);
            SetUtcRange(start, start.AddYears(1), out afterUtc, out beforeUtc);
            text = text.Remove(m.Index, m.Length);
            return true;
        }

        return false;
    }

    private static bool TryDate(Match m, out DateTime localDate)
    {
        localDate = default;
        if (!int.TryParse(m.Groups["y"].Value, out var y) ||
            !int.TryParse(m.Groups["m"].Value, out var mo) ||
            !int.TryParse(m.Groups["d"].Value, out var d) ||
            y is < 1900 or > 2200 || mo is < 1 or > 12 || d is < 1 or > 31)
        {
            return false;
        }
        try
        {
            localDate = new DateTime(y, mo, d, 0, 0, 0, DateTimeKind.Local);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private static bool TryYearMonth(Match m, out DateTime localMonthStart)
    {
        localMonthStart = default;
        if (!int.TryParse(m.Groups["y"].Value, out var y) ||
            !int.TryParse(m.Groups["m"].Value, out var mo) ||
            y is < 1900 or > 2200 || mo is < 1 or > 12)
        {
            return false;
        }
        localMonthStart = new DateTime(y, mo, 1, 0, 0, 0, DateTimeKind.Local);
        return true;
    }

    private static bool TryMonthNumber(string text, out int month)
    {
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out month))
            return month is >= 1 and <= 12;
        if (TryNumber(text, out month)) return month is >= 1 and <= 12;
        month = 0;
        return false;
    }

    private static bool TryNumber(string text, out int value)
    {
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value)) return true;
        value = 0;
        if (string.IsNullOrEmpty(text)) return false;
        text = text.Replace('两', '二');
        var digits = "零一二三四五六七八九";
        if (text == "十") { value = 10; return true; }
        var tenIdx = text.IndexOf('十');
        if (tenIdx >= 0)
        {
            var tens = tenIdx == 0 ? 1 : digits.IndexOf(text[0]);
            var ones = tenIdx == text.Length - 1 ? 0 : digits.IndexOf(text[tenIdx + 1]);
            if (tens < 0 || ones < 0) return false;
            value = tens * 10 + ones;
            return true;
        }
        if (text.Length == 1)
        {
            var n = digits.IndexOf(text[0]);
            if (n < 0) return false;
            value = n;
            return true;
        }
        return int.TryParse(text, out value);
    }

    private static void SetUtcRange(DateTime localStart, DateTime localEnd, out DateTime? afterUtc, out DateTime? beforeUtc)
    {
        afterUtc = ToUtc(localStart);
        beforeUtc = ToUtc(localEnd);
    }

    private static DateTime ToUtc(DateTime local)
        => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Local), TimeZoneInfo.Local);
}
