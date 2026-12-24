namespace QuickPalette.Domain.Services;

using QuickPalette.Domain.Models;

/// <summary>自定义 AI 快捷选项的边界与清洗：限制数量、名称/提示词长度，去掉空项和重复 id。</summary>
public static class AiCustomPromptSanitizer
{
    public const int MaxCount = 20;
    public const int MaxNameChars = 24;
    public const int MaxPromptChars = 1000;

    public static List<AiCustomPrompt> Normalize(IEnumerable<AiCustomPrompt>? source)
    {
        var result = new List<AiCustomPrompt>();
        if (source is null) return result;

        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in source)
        {
            if (item is null) continue;
            var name = CleanSingleLine(item.Name);
            var prompt = (item.Prompt ?? string.Empty)
                .Replace("\r\n", "\n")
                .Replace('\r', '\n')
                .Trim();
            if (name.Length == 0 || prompt.Length == 0) continue;

            if (name.Length > MaxNameChars) name = name[..MaxNameChars];
            if (prompt.Length > MaxPromptChars) prompt = prompt[..MaxPromptChars];

            var id = string.IsNullOrWhiteSpace(item.Id) ? string.Empty : item.Id.Trim();
            if (id.Length == 0 || !seenIds.Add(id))
            {
                id = Guid.NewGuid().ToString("N");
                seenIds.Add(id);
            }

            result.Add(new AiCustomPrompt { Id = id, Name = name, Prompt = prompt });
            if (result.Count >= MaxCount) break;
        }

        return result;
    }

    private static string CleanSingleLine(string? text)
        => (text ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
}
