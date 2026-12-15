namespace QuickPalette.AI.Prompts;

using System.Text;

/// <summary>
/// 第四阶段模型辅助：把自然语言文件查询转成 JSON 结构化筛选条件。
/// 模型只做解析；文件列表由本地 USN 索引返回，模型不生成文件名、不读文件内容。
/// </summary>
public static class FileSearchQueryPrompts
{
    public const int MaxQueryChars = 500;

    public static AiChatRequest BuildRequest(
        string model,
        string query,
        DateTimeOffset nowLocal,
        IReadOnlyDictionary<string, string>? folderAliases = null)
    {
        var trimmed = (query ?? string.Empty).Trim();
        if (trimmed.Length > MaxQueryChars) trimmed = trimmed[..MaxQueryChars];

        var system = new StringBuilder();
        system.AppendLine("你是轻启（QuickPalette）的文件元数据查询解析器。把用户的中文/英文自然语言查询转换成且仅转换成一个 JSON 对象。");
        system.AppendLine("只输出一个 JSON 对象，不要 Markdown、不要代码围栏、不要解释。");
        system.AppendLine("JSON 结构：");
        system.AppendLine("{");
        system.AppendLine("  \"nameKeywords\": [\"文件名中必须全部出现的词\"],");
        system.AppendLine("  \"extensions\": [\".pdf\"],");
        system.AppendLine("  \"modifiedAfter\": \"ISO 8601 带时区的下界（含）或 null\",");
        system.AppendLine("  \"modifiedBefore\": \"ISO 8601 带时区的上界（不含）或 null\",");
        system.AppendLine("  \"pathContains\": \"完整路径中必须包含的片段或 null\",");
        system.AppendLine("  \"directoriesOnly\": false,");
        system.AppendLine("  \"unsupportedReason\": null");
        system.AppendLine("}");
        system.AppendLine("硬性规则：");
        system.AppendLine("1. 本地 USN 索引只有：文件名、扩展名、修改时间（分钟精度）、是否目录、完整路径。");
        system.AppendLine("2. 索引没有文件大小、文件正文、作者、标签、图片视觉内容。用户若依赖这些（如“大于10MB”“正文包含某词”“蓝色背景”），把 unsupportedReason 写成简短中文原因，其余字段留空/null。");
        system.AppendLine("3. nameKeywords 只放文件名中可能出现的短词，最多 4 个、优先 1–3 个；不要放日期/时间词、类型词、口语填充词（如“帮我找一下”“关于”“的”）。多个关键词是模糊匹配线索，不要求全部出现（命中越多排名越靠前）；不要把“证书/文档/报告/文件/照片/截图/资料”等泛称当成关键词，除非用户明确说文件名包含这类词。没有明确关键词就用空数组。");
        system.AppendLine("4. extensions 使用小写并带前导点，例如 .pdf、.docx、.png。没有类型限制用空数组。不要臆造类型映射之外的扩展名。");
        system.AppendLine("5. modifiedAfter / modifiedBefore 用 ISO 8601 带本地时区偏移；范围是 After <= 修改时间 < Before。相对时间以“当前本地时间”计算。");
        system.AppendLine("6. pathContains 若用户提到下面的目录别名，直接填别名文本（如「下载」），由轻启在本机映射为真实路径；不要输出任何本机用户目录的绝对路径、用户名或编造的路径。若提到盘符，填 D:\\ 形式；没有明确目录用 null。目录别名不要当文件名关键词。");
        system.AppendLine("7. directoriesOnly 仅在用户明确要找文件夹/目录时为 true。");
        system.AppendLine("8. 不要把用户查询里没有的内容加进结果。无法理解就所有条件留空/null 并设 unsupportedReason 说明。");
        system.AppendLine();
        system.AppendLine("当前本地时间：" + nowLocal.ToString("yyyy-MM-dd HH:mm:ss zzz"));
        if (folderAliases is { Count: > 0 })
        {
            var names = folderAliases.Keys
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .OrderBy(k => k, StringComparer.OrdinalIgnoreCase);
            system.AppendLine("可用目录别名（pathContains 只填别名）：" + string.Join("、", names));
        }

        var user = "用户查询：" + trimmed;
        return new AiChatRequest(
            model,
            new[] { AiChatMessage.System(system.ToString()), AiChatMessage.User(user) },
            MaxTokens: 500,
            Temperature: 0);
    }
}
