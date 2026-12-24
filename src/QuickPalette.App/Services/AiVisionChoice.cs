namespace QuickPalette.App.Services;

using QuickPalette.AI.Prompts;
using QuickPalette.Domain.Models;

/// <summary>
/// AI 识图/AI 看图的选项：内置任务或用户自定义快捷提示词（名称 + 提示词）。
/// 用于下拉框与截图工具栏「AI 识图」弹出菜单，两处显示/发送逻辑一致。
/// </summary>
public sealed record AiVisionChoice(VisionAiTask? BuiltinTask, string? CustomPrompt, string? CustomLabel)
{
    public bool IsCustom => BuiltinTask is null;

    public bool IsAsk => BuiltinTask == VisionAiTask.Ask;

    public string Label => IsCustom
        ? string.IsNullOrWhiteSpace(CustomLabel) ? "自定义选项" : CustomLabel!
        : LabelFor(BuiltinTask!.Value);

    public static string LabelFor(VisionAiTask task) => task switch
    {
        VisionAiTask.Explain => "解释截图内容",
        VisionAiTask.Summarize => "总结图片内容",
        VisionAiTask.TableToMarkdown => "提取表格为 Markdown",
        VisionAiTask.TranslateZh => "翻译界面文字成中文",
        VisionAiTask.Ask => "自由提问",
        _ => task.ToString()
    };

    public static IReadOnlyList<AiVisionChoice> BuiltIns { get; } = new[]
    {
        FromTask(VisionAiTask.Explain),
        FromTask(VisionAiTask.Summarize),
        FromTask(VisionAiTask.TableToMarkdown),
        FromTask(VisionAiTask.TranslateZh),
        FromTask(VisionAiTask.Ask)
    };

    public static AiVisionChoice FromTask(VisionAiTask task) => new(task, null, null);

    public static AiVisionChoice FromCustom(AiCustomPrompt option) => new(null, option.Prompt, option.Name);
}
