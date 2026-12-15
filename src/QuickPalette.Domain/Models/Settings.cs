namespace QuickPalette.Domain.Models;

/// <summary>
/// 应用配置（分层配置：默认 < 用户 < 便携覆盖）
/// </summary>
public class Settings
{
    /// <summary>
    /// 全局热键（默认 Alt+S）
    /// </summary>
    public string Hotkey { get; set; } = "Alt+S";

    /// <summary>
    /// 启动时自动显示"使用提示"（演示网页；勾选"下次不再自动显示"后置 false。2.1.0）
    /// </summary>
    public bool ShowDemoOnStartup { get; set; } = true;

    // ── 中键轮盘（2.4.0）──

    /// <summary>启用中键轮盘（按住+移动触发，快按保留原生中键行为）</summary>
    public bool WheelEnabled { get; set; } = true;

    /// <summary>触发键：Middle / X1 / X2（默认中键）</summary>
    public string WheelTriggerButton { get; set; } = "Middle";

    /// <summary>触发灵敏度：唤出轮盘所需移动距离（像素）</summary>
    public int WheelSensitivity { get; set; } = 12;

    /// <summary>黑名单进程名（不含 .exe；与内置 FPS/CAD 清单合并生效）</summary>
    public List<string> WheelBlacklist { get; set; } = new();

    /// <summary>用户停用的内置扇区动作 id（search/shelf/shot/record/settings/demo；2.5.0）
    /// ——停用后该扇区显示为空槽不响应，方向布局保持不变（肌肉记忆不乱）</summary>
    public List<string> WheelDisabledBuiltins { get; set; } = new();

    /// <summary>自定义扇区 A：任意路径（exe / 文件夹 / 文件）</summary>
    public string? WheelCustomSlotA { get; set; }

    /// <summary>自定义扇区 B：任意路径（exe / 文件夹 / 文件）</summary>
    public string? WheelCustomSlotB { get; set; }

    /// <summary>
    /// 开机自启
    /// </summary>
    public bool AutoStart { get; set; }

    /// <summary>
    /// 主题（dark/light/system，默认跟随系统）
    /// </summary>
    public string Theme { get; set; } = "system";

    /// <summary>
    /// 最大结果条数
    /// </summary>
    public int MaxResults { get; set; } = 10;

    /// <summary>
    /// 本地文件搜索（Everything 式，需管理员权限的索引 Worker）
    /// </summary>
    public bool FileSearchEnabled { get; set; } = true;

    /// <summary>
    /// 文档预览：单击文档结果时在面板旁弹出预览窗口（关闭后单击仅选中）
    /// </summary>
    public bool PreviewEnabled { get; set; } = true;

    /// <summary>
    /// DeepSeek 网络搜索快捷模式（输入 DS 后按 Tab 进入；需登录 DeepSeek 账号才能使用网络搜索）
    /// </summary>
    public bool DeepSeekSearchEnabled { get; set; } = true;

    // ---------- AI 助手（2.8.0 第一阶段：仅 DeepSeek） ----------

    /// <summary>AI 助手总开关（默认关；关闭时 OCR 结果窗不显示 AI 入口）</summary>
    public bool AiEnabled { get; set; }

    /// <summary>DeepSeek API 根地址（官方 https://api.deepseek.com；也允许完整 chat/completions 地址）</summary>
    public string AiApiBaseUrl { get; set; } = "https://api.deepseek.com";

    /// <summary>DeepSeek 模型名（默认 deepseek-chat；可填 deepseek-reasoner）</summary>
    public string AiModel { get; set; } = "deepseek-chat";

    // API Key 不在此处：由 DpapiSecretStore 以当前 Windows 用户 DPAPI 加密单独保存。

    /// <summary>
    /// 启用的候选来源
    /// </summary>
    public List<string> ScanSources { get; set; } = new()
    {
        "StartMenu",
        "Registry",
        "Uwp",
        "Process"
    };

    /// <summary>
    /// 过滤关键词黑名单（含设计 5.2 全清单）
    /// </summary>
    public List<string> FilterKeywords { get; set; } = new()
    {
        "uninstall", "卸载", "modify", "repair", "update", "updater",
        "setup", "install", "helper", "crash", "report", "telemetry",
        "readme", "documentation", "service", "daemon",
        "launcher", "patch", "redist", "vcredist", "unins000"
    };

    /// <summary>
    /// 过滤路径黑名单
    /// </summary>
    public List<string> FilterPaths { get; set; } = new()
    {
        @"C:\Windows\System32",
        @"C:\Windows\SysWOW64",
        @"C:\Windows\WinSxS",
        @"C:\Windows\Microsoft.NET"
    };

    /// <summary>
    /// 允许运行中捕获
    /// </summary>
    public bool AutoCaptureEnabled { get; set; } = true;

    /// <summary>
    /// 自动备份周期（天）
    /// </summary>
    public int BackupIntervalDays { get; set; } = 7;

    /// <summary>
    /// 匿名统计（默认关闭）
    /// </summary>
    public bool TelemetryEnabled { get; set; }

    /// <summary>
    /// 永不过滤白名单（名称或路径命中即放行，优先于一切过滤规则）
    /// </summary>
    public List<string> Whitelist { get; set; } = new();

    /// <summary>
    /// 过滤 WindowsApps 明显系统组件（设置、反馈中心等）
    /// </summary>
    public bool FilterSystemComponents { get; set; } = true;

    /// <summary>
    /// 语言
    /// </summary>
    public string Locale { get; set; } = "zh-CN";

    // ================= 截图插件 =================

    /// <summary>截图全局快捷键（默认 Alt+D，冲突检测见 HotkeyService.TryRegisterHotkey）</summary>
    public string ScreenshotHotkey { get; set; } = "Alt+D";

    /// <summary>智能框选窗口（光标下高亮候选，单击选中）</summary>
    public bool ScreenshotSmartSelect { get; set; } = true;

    /// <summary>截图保存目录（空 = 我的图片\轻启截图）</summary>
    public string ScreenshotSaveDir { get; set; } = string.Empty;

    /// <summary>文件命名模板（yyyy/MM/dd/HH/mm/ss 占位符）</summary>
    public string ScreenshotFileNameTemplate { get; set; } = "截图_yyyyMMdd_HHmmss";

    /// <summary>默认标注工具（rect/ellipse/arrow/brush/highlight/text/mosaic）</summary>
    public string ScreenshotDefaultTool { get; set; } = "rect";

    /// <summary>取色器主格式（hex/rgb/hsl）</summary>
    public string ScreenshotColorFormat { get; set; } = "hex";

    /// <summary>马赛克粒度（像素块大小）</summary>
    public int ScreenshotMosaicGranularity { get; set; } = 12;

    // ---------- 工具箱 ----------

    /// <summary>窗口置顶工具：启用（快捷键切换当前窗口置顶）</summary>
    public bool TopmostToolEnabled { get; set; } = true;

    /// <summary>窗口置顶快捷键</summary>
    public string TopmostHotkey { get; set; } = "Alt+F";

    /// <summary>U盘小助手：插入 U盘时弹出"打开文件夹 / 弹出"快捷操作</summary>
    public bool UsbAssistantEnabled { get; set; } = true;

    // ---------- 链接助手 ----------

    /// <summary>链接助手总开关：复制链接时右上角提示跳转</summary>
    public bool LinkAssistantEnabled { get; set; } = true;

    /// <summary>分类开关：会议办公</summary>
    public bool LinkCatMeeting { get; set; } = true;

    /// <summary>分类开关：远程控制</summary>
    public bool LinkCatRemote { get; set; } = true;

    /// <summary>分类开关：网盘</summary>
    public bool LinkCatCloud { get; set; } = true;

    /// <summary>分类开关：下载</summary>
    public bool LinkCatDownload { get; set; } = true;

    /// <summary>分类开关：影音视频</summary>
    public bool LinkCatMedia { get; set; } = true;

    /// <summary>分类开关：网页链接（兜底）</summary>
    public bool LinkCatWeb { get; set; } = true;

    /// <summary>分类开关：其他（QQ/邮件/电话）</summary>
    public bool LinkCatOther { get; set; } = true;

    /// <summary>同链接重复提醒间隔（分钟，0=不限）</summary>
    public int LinkDedupMinutes { get; set; } = 10;

    /// <summary>智能直跳：轻量嗅探邀请页提取真实协议直接打开客户端（失败自动回退浏览器）</summary>
    public bool LinkSmartJump { get; set; } = true;

    // ---------- 录屏 ----------

    /// <summary>录屏帧率（15/24/30）</summary>
    public int RecordFps { get; set; } = 30;

    /// <summary>录屏默认开启麦克风</summary>
    public bool RecordMicEnabled { get; set; }

    /// <summary>录屏默认录制系统声音（内录）</summary>
    public bool RecordSystemAudioEnabled { get; set; } = true;

    /// <summary>录屏保存目录（空=默认 %USERPROFILE%\Videos\轻启录制\）</summary>
    public string RecordSaveDir { get; set; } = string.Empty;

    /// <summary>录屏文件名模板</summary>
    public string RecordFileNameTemplate { get; set; } = "录屏_yyyyMMdd_HHmmss";

    // ---------- 启动器首页（P0 借鉴 Pane） ----------

    /// <summary>剪贴板历史：启用</summary>
    public bool ClipboardHistoryEnabled { get; set; } = true;

    /// <summary>剪贴板历史呼出热键（默认 Alt+V）</summary>
    public string ClipboardHotkey { get; set; } = "Alt+V";

    /// <summary>剪贴板历史：不记录的程序（进程名，如 keepass.exe）</summary>
    public List<string> ClipboardExcludePrograms { get; set; } = new();

    /// <summary>超级中转窗：拖拽暂存坞（拖文件/文字时右下角出现暂存窗）</summary>
    public bool DragDockEnabled { get; set; } = true;

    /// <summary>首页：已固定卡片区</summary>
    public bool HomeShowPinned { get; set; } = true;

    /// <summary>首页：最近文件</summary>
    public bool HomeShowRecentFiles { get; set; } = true;

    /// <summary>首页：快捷动作行（截图/录屏/OCR/关机）</summary>
    public bool HomeShowQuickActions { get; set; } = true;

    /// <summary>首页：待办清单模块</summary>
    public bool HomeShowTodo { get; set; } = true;

    /// <summary>首页：倒计时模块</summary>
    public bool HomeShowCountdown { get; set; } = true;

    /// <summary>首页：剪贴板最近 3 条模块</summary>
    public bool HomeShowClipboard { get; set; } = true;

    /// <summary>首页：最近截图/录屏模块</summary>
    public bool HomeShowRecentShots { get; set; } = true;

    /// <summary>首页：常用文件夹模块</summary>
    public bool HomeShowFolders { get; set; } = true;

    /// <summary>首页：文件夹映射模块（目标文件夹，空=未设置）</summary>
    public string HomeMappedFolder { get; set; } = string.Empty;

    /// <summary>首页：文件夹映射模块开关</summary>
    public bool HomeShowMappedFolder { get; set; } = true;

    /// <summary>复制即附件：启用</summary>
    public bool AttachmentEnabled { get; set; } = true;

    /// <summary>复制即附件：有效窗口（秒）</summary>
    public int AttachmentWindowSeconds { get; set; } = 10;

    /// <summary>查询动作条（网络搜索快捷）</summary>
    public bool QueryActionsEnabled { get; set; } = true;

    /// <summary>文件对话框跳转热键（Ctrl+G）</summary>
    public bool FolderJumpEnabled { get; set; } = true;

    /// <summary>
    /// Schema 版本号
    /// </summary>
    public int SchemaVersion { get; set; } = 1;
}
