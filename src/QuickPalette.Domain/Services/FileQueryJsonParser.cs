namespace QuickPalette.Domain.Services;

using System.Text.Json;
using QuickPalette.Domain.Models;

/// <summary>模型返回的结构化文件筛选 JSON 校验/解析：只接受真实索引支持的五类元数据。</summary>
public sealed record FileQueryJsonParseResult(FileMetadataQuery? Query, string Error, bool Unsupported = false);

public static class FileQueryJsonParser
{
    public static FileQueryJsonParseResult Parse(string? modelText)
    {
        var text = (modelText ?? string.Empty).Trim();
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start)
            return new FileQueryJsonParseResult(null, "AI 没有返回 JSON 筛选条件。");
        try
        {
            using var doc = JsonDocument.Parse(text[start..(end + 1)]);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new FileQueryJsonParseResult(null, "AI 返回的筛选条件不是对象。");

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
                NameKeywords = keywords.Take(6).ToList(),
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

    private static bool TryReadDate(JsonElement root, string name, out DateTime? value, out string error)
    {
        value = null;
        error = string.Empty;
        var raw = ReadString(root, name);
        if (string.IsNullOrWhiteSpace(raw)) return true;
        if (!DateTimeOffset.TryParse(raw.Trim(), out var dto))
        {
            error = $"AI 返回的 {name} 不是有效时间：{raw}";
            return false;
        }
        value = dto.UtcDateTime;
        return true;
    }
}
