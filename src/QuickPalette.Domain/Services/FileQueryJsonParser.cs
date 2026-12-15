namespace QuickPalette.Domain.Services;

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using QuickPalette.Domain.Models;

/// <summary>模型返回的结构化文件筛选 JSON 校验/解析：只接受真实索引支持的五类元数据。</summary>
public sealed record FileQueryJsonParseResult(FileMetadataQuery? Query, string Error, bool Unsupported = false);

public static class FileQueryJsonParser
{
    private static readonly Regex IsoWithOffsetPattern = new(
        @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(?::\d{2})?(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> AllowedFields = new(StringComparer.Ordinal)
    {
        "nameKeywords", "extensions", "modifiedAfter", "modifiedBefore",
        "pathContains", "directoriesOnly", "unsupportedReason"
    };

    public static FileQueryJsonParseResult Parse(string? modelText)
    {
        var text = (modelText ?? string.Empty).Trim();
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start)
            return new FileQueryJsonParseResult(null, "AI 没有返回 JSON 筛选条件。");
        try
        {
            // JsonDocument 默认最大深度 64；这里进一步收紧到 16，筛选条件不需要更深的嵌套。
            using var doc = JsonDocument.Parse(text[start..(end + 1)], new JsonDocumentOptions { MaxDepth = 16 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new FileQueryJsonParseResult(null, "AI 返回的筛选条件不是对象。");

            var shapeError = ValidateShape(root);
            if (shapeError is not null) return new FileQueryJsonParseResult(null, shapeError);

            var unsupported = ReadString(root, "unsupportedReason");
            if (!string.IsNullOrWhiteSpace(unsupported))
                return new FileQueryJsonParseResult(null, unsupported.Trim(), Unsupported: true);

            var keywords = new List<string>();
            if (root.TryGetProperty("nameKeywords", out var kw) && kw.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in kw.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String) continue;
                    var s = (item.GetString() ?? string.Empty).Trim();
                    if (s.Length == 0) continue;
                    if (s.Length > 60) s = s[..60];
                    if (!keywords.Contains(s, StringComparer.OrdinalIgnoreCase)) keywords.Add(s);
                }
            }

            var extensions = new List<string>();
            if (root.TryGetProperty("extensions", out var ex) && ex.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in ex.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String) continue;
                    var s = (item.GetString() ?? string.Empty).Trim().ToLowerInvariant();
                    if (s.Length == 0 || s.Length > 17) continue;
                    if (!s.StartsWith('.')) s = "." + s;
                    if (s.Any(ch => !(char.IsLetterOrDigit(ch) || ch is '.' or '_' or '-' or '+'))) continue;
                    if (!extensions.Contains(s, StringComparer.OrdinalIgnoreCase)) extensions.Add(s);
                }
            }

            if (!TryReadDate(root, "modifiedAfter", out var after, out var dateError) ||
                !TryReadDate(root, "modifiedBefore", out var before, out dateError))
            {
                return new FileQueryJsonParseResult(null, dateError);
            }
            if (after is not null && before is not null && after >= before)
                return new FileQueryJsonParseResult(null, "AI 返回的时间范围无效。");

            var pathContains = ReadString(root, "pathContains");
            if (!string.IsNullOrWhiteSpace(pathContains))
            {
                pathContains = pathContains.Trim();
                if (pathContains.Length > 500) pathContains = pathContains[..500];
            }
            else
            {
                pathContains = null;
            }

            var directoriesOnly = root.TryGetProperty("directoriesOnly", out var dir) &&
                                  dir.ValueKind == JsonValueKind.True;

            var query = new FileMetadataQuery
            {
                NameKeywords = keywords.Take(4).ToList(),
                // 模型给出的多个关键词是“用户可能记得的名字线索”，允许缺一个，不当作全部硬匹配。
                MatchAllNameKeywords = false,
                Extensions = extensions.Take(20).ToList(),
                ModifiedAfterUtc = after,
                ModifiedBeforeUtc = before,
                PathContains = pathContains,
                DirectoriesOnly = directoriesOnly
            };
            if (!query.HasAnyFilter)
                return new FileQueryJsonParseResult(null, "AI 没有给出可用的文件筛选条件。");
            return new FileQueryJsonParseResult(query, string.Empty);
        }
        catch (JsonException ex)
        {
            return new FileQueryJsonParseResult(null, "AI 返回的筛选条件不是有效 JSON：" + ex.Message);
        }
    }

    private static string? ReadString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value)) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static string? ValidateShape(JsonElement root)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
        {
            var name = property.Name;
            if (!AllowedFields.Contains(name))
                return "AI 返回了不支持的筛选字段：" + name;
            if (!seen.Add(name))
                return "AI 返回的 JSON 包含重复字段：" + name;

            var kind = property.Value.ValueKind;
            switch (name)
            {
                case "nameKeywords":
                case "extensions":
                    if (kind is not (JsonValueKind.Array or JsonValueKind.Null))
                        return $"AI 返回的 {name} 必须是字符串数组。";
                    break;
                case "modifiedAfter":
                case "modifiedBefore":
                case "pathContains":
                case "unsupportedReason":
                    if (kind is not (JsonValueKind.String or JsonValueKind.Null))
                        return $"AI 返回的 {name} 必须是字符串或 null。";
                    break;
                case "directoriesOnly":
                    if (kind is not (JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null))
                        return "AI 返回的 directoriesOnly 必须是布尔值。";
                    break;
            }
        }
        return null;
    }

    private static bool TryReadDate(JsonElement root, string name, out DateTime? value, out string error)
    {
        value = null;
        error = string.Empty;
        var raw = ReadString(root, name);
        if (string.IsNullOrWhiteSpace(raw)) return true;
        var trimmed = raw.Trim();
        if (!IsoWithOffsetPattern.IsMatch(trimmed) ||
            !DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var dto))
        {
            error = $"AI 返回的 {name} 不是带时区的 ISO 8601 时间：{raw}";
            return false;
        }
        if (dto.Year is < 1900 or > 2200)
        {
            error = $"AI 返回的 {name} 超出支持的时间范围：{raw}";
            return false;
        }
        value = dto.UtcDateTime;
        return true;
    }
}
