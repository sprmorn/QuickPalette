namespace QuickPalette.App.Services;

using QuickPalette.Domain.Models;

/// <summary>
/// 命令模式/主面板需要的宿主能力（由 App 注入）。
/// 集中在这里是为了让 MainWindow 不直接依赖 App 的生命周期细节。
/// </summary>
public sealed class PaletteHostActions
{
    /// <summary>打开设置窗口（设置保存后由 App 负责重新应用主题/MaxResults 等）</summary>
    public required Action OpenSettings { get; init; }

    /// <summary>打开"批量导入"向导（扫描开始菜单/注册表/UWP，勾选入库后自动刷新）</summary>
    public required Action OpenImportWizard { get; init; }

    /// <summary>打开"添加应用"窗口（可预填；保存入库与刷新由 App 负责）</summary>
    public required Action<AppItem?> ShowAddApp { get; init; }

    /// <summary>切换并持久化主题（dark / light / system）</summary>
    public required Action<string> SwitchTheme { get; init; }

    /// <summary>立即备份数据</summary>
    public required Action BackupNow { get; init; }

    /// <summary>捕获当前前台窗口进程并预填入库</summary>
    public required Action CaptureCurrentWindow { get; init; }

    /// <summary>打开截图覆盖层（Alt+D / &gt;snap / 托盘入口）</summary>
    public required Action TakeScreenshot { get; init; }

    /// <summary>文档预览开关是否启用（设置中可关闭；关闭后单击文档仅选中）</summary>
    public required Func<bool> IsPreviewEnabled { get; init; }

    /// <summary>DeepSeek 网络搜索快捷模式是否启用（设置中可关闭；关闭后 DS+Tab 不触发）</summary>
    public required Func<bool> IsDeepSeekSearchEnabled { get; init; }

    /// <summary>AI 助手总开关（设置 → AI 助手；AI 提问/AI 找文件按钮只在启用时出现）</summary>
    public required Func<bool> IsAiEnabled { get; init; }

    /// <summary>打开 AI 上下文提问（可携带初始问题；主面板查询动作条/&gt;ai 命令调用）</summary>
    public required Action<string> OpenAiContext { get; init; }

    /// <summary>打开 AI 自然语言找文件（主面板查询动作条/&gt;find 命令调用）</summary>
    public required Action<string> OpenAiFileSearch { get; init; }

    /// <summary>打开单文档 AI 助手（预览窗口「AI 解读」按钮调用）</summary>
    public required Action<string> OpenAiDocument { get; init; }

    /// <summary>把搜索结果的真实文件/程序路径加入超级中转站（写 store 并刷新已打开的中转窗）</summary>
    public required Action<IReadOnlyList<string>> AddToClipboardShelf { get; init; }

    /// <summary>当前生效设置（首页模块开关/附件窗口等实时读取）</summary>
    public required Func<Settings> GetSettings { get; init; }
}
