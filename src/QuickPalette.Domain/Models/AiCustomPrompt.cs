namespace QuickPalette.Domain.Models;

/// <summary>
/// 用户在 设置 → AI 助手 中自定义的快捷选项（显示名称 + 提示词）。
/// 提示词只作为本轮 AI 任务指令，不会被解析成命令、脚本或可执行操作。
/// </summary>
public sealed class AiCustomPrompt
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>下拉框/弹出选项里显示的名称。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>用户自定义的任务提示词（纯文本）。</summary>
    public string Prompt { get; set; } = string.Empty;
}
