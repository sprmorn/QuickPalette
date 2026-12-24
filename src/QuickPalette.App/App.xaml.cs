namespace QuickPalette.App;

using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuickPalette.App.Screenshot;
using QuickPalette.App.Services;
using QuickPalette.Application.Events;
using QuickPalette.Domain.Contracts;
using QuickPalette.Domain.Models;
using QuickPalette.Domain.Services;
using QuickPalette.Infrastructure.Launchers;
using QuickPalette.Infrastructure.Scanners;
using QuickPalette.Infrastructure.Singleton;
using QuickPalette.Infrastructure.Storage;
using Serilog;

/// <summary>
/// 应用程序入口。
/// 稳定性约定：
///  - 挂全局异常兜底（Dispatcher / TaskScheduler / AppDomain），非致命异常记日志不退出；
///  - OnStartup 的迁移/仓储加载失败走降级（提示 + 空列表），绝不启动即崩；
///  - 所有 async void 事件处理器自带 try/catch。
/// </summary>
public partial class App : System.Windows.Application
{
    private SingleInstanceLock? _instanceLock;
    private TrayService? _trayService;
    private MainWindow? _mainWindow;
    private EventBus? _eventBus;
    private ILogger? _logger;
    private HotkeyService? _hotkeyService;

    /// <summary>截图模块（覆盖层/钉图编排，独立于搜索核心）</summary>
    private ScreenshotService? _screenshotService;

    /// <summary>截图全局热键（独立实例：与主唤起热键互不影响、互不回滚）</summary>
    private HotkeyService? _screenshotHotkeyService;

    /// <summary>工具箱/小助手：置顶窗口热键、U盘监听、链接助手、录屏编排</summary>
    private HotkeyService? _topmostHotkeyService;
    private HotkeyService? _folderJumpHotkeyService;
    private HotkeyService? _clipboardHotkeyService;
    private ClipboardHistoryStore? _clipboardHistoryStore;
    private ClipboardHistoryWindow? _clipboardHistoryWindow;
    private DragDockWatcher? _dragDockWatcher;

    /// <summary>启用/停用拖拽暂存坞</summary>
    private void ApplyDragDock(bool enabled)
    {
        try
        {
            if (!enabled)
            {
                _dragDockWatcher?.Dispose();
                _dragDockWatcher = null;
                return;
            }

            if (_dragDockWatcher != null)
            {
                _dragDockWatcher.Start();
                return;
            }

            // 提权自检：管理员运行时 UIPI 拦截普通权限拖入（鼠标=禁止图标）——与安装器首次运行同根，日志直证
            try
            {
                using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
                if (new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))
                {
                    _logger.Warning("QuickPalette 正以管理员运行：UIPI 会拦截普通权限的拖入（暂存坞显示禁止图标），建议以普通权限运行");
                }
            }
            catch
            {
            }

            _dragDockWatcher = new DragDockWatcher(_clipboardHistoryStore!, () =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    // 拖入暂存坞后：中转窗开着则刷新；被收起则自动现身展示新条目
                    if (_clipboardHistoryWindow is { IsLoaded: true })
                    {
                        _clipboardHistoryWindow.Refresh();
                    }
                    else
                    {
                        _clipboardHistoryWindow = new ClipboardHistoryWindow(_clipboardHistoryStore!, ClipboardAiAction());
                        _clipboardHistoryWindow.Closed += (_, _) => _clipboardHistoryWindow = null;
                        _clipboardHistoryWindow.Show();
                        _clipboardHistoryWindow.Activate();
                    }
                });
            });
            _dragDockWatcher.Start();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Apply drag dock failed");
        }
    }

    /// <summary>注册/注销剪贴板历史热键（默认 Alt+V）</summary>
    private void ApplyClipboardHotkey(string hotkey, bool enabled)
    {
        try
        {
            _clipboardHotkeyService?.Dispose();
            _clipboardHotkeyService = null;
            if (!enabled)
            {
                return;
            }

            _clipboardHotkeyService = new HotkeyService(_logger);
            if (!_clipboardHotkeyService.TryRegisterHotkey(
                    string.IsNullOrWhiteSpace(hotkey) ? "Alt+V" : hotkey,
                    ToggleClipboardHistory, out var err))
            {
                _logger.Warning("Clipboard hotkey failed: {Error}", err);
                _clipboardHotkeyService.Dispose();
                _clipboardHotkeyService = null;
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Apply clipboard hotkey failed");
        }
    }

    /// <summary>呼出/收起剪贴板历史面板</summary>
    private void ToggleClipboardHistory()
    {
        try
        {
            if (_clipboardHistoryWindow is { IsLoaded: true })
            {
                _clipboardHistoryWindow.Close();
                _clipboardHistoryWindow = null;
                return;
            }

            if (_clipboardHistoryStore == null)
            {
                return;
            }

            _clipboardHistoryWindow = new ClipboardHistoryWindow(_clipboardHistoryStore, ClipboardAiAction());
            _clipboardHistoryWindow.Closed += (_, _) => _clipboardHistoryWindow = null;
            _clipboardHistoryWindow.Show();
            _clipboardHistoryWindow.Activate();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Toggle clipboard history failed");
        }
    }

    /// <summary>主搜索窗右键「添加到中转站」：把文件/程序路径记为一条 files 条目；中转窗开着则刷新。</summary>
    private void AddPathsToClipboardShelf(IReadOnlyList<string> paths)
    {
        try
        {
            if (_clipboardHistoryStore == null || paths == null || paths.Count == 0) return;
            var files = paths
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (files.Count == 0) return;
            _clipboardHistoryStore.Record("files", null, files, null, "主搜索窗");
            if (_clipboardHistoryWindow is { IsLoaded: true })
            {
                _clipboardHistoryWindow.Refresh();
            }
            _logger?.Information("Added {Count} item(s) to clipboard shelf from main search", files.Count);
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "Add to clipboard shelf failed");
        }
    }
    private UsbDriveMonitor? _usbMonitor;
    private LinkAssistantService? _linkAssistant;
    private Recorder.RecordingService? _recordingService;
    private RadialWheelService? _radialWheel;
    private bool _recordingByWheel;

    /// <summary>轮盘"录屏"扇区：开始/停止全屏录制（flag 记账，外部停止后自动复位）</summary>
    private void ToggleRecordingForWheel()
    {
        try
        {
            if (_recordingByWheel)
            {
                _recordingByWheel = false;
                _recordingService?.RequestStop();
                return;
            }

            var vs = System.Windows.Forms.SystemInformation.VirtualScreen;
            _recordingByWheel = true;
            _recordingService?.Start(vs);
        }
        catch (Exception ex)
        {
            _recordingByWheel = false;
            _logger.Warning(ex, "Wheel record toggle failed");
        }
    }
    private ScreenshotOcrService? _ocrService;
    private AiChatService? _aiChatService;
    private AiVisionService? _aiVisionService;
    private string? _lastOcrText; // 本次会话最近一次 OCR 结果，仅内存；用于第三阶段上下文

    /// <summary>选区文字识别：先捕获图像（在弹窗之前！否则会把面板截进识别区），
    /// 再弹结果窗，后台双引擎识别后回填</summary>
    private async Task RunOcrAsync(System.Drawing.Rectangle region)
    {
        if (_ocrService == null)
        {
            return;
        }

        try
        {
            var (bgra, w, h) = ScreenshotOcrService.CaptureRegion(region);
            var visionAvailable = _currentSettings?.AiEnabled == true && _currentSettings?.AiVisionEnabled == true;
            var window = new Ocr.OcrResultWindow(_currentSettings?.AiEnabled == true, visionAvailable);
            window.AiRequested += OpenAiOcrWindow;
            window.AiVisionRequested += OpenAiVisionWindow;
            window.SetSourceImage(bgra, w, h);
            window.ShowRecognizing();
            var result = await _ocrService.RecognizeAsync(bgra, w, h);
            _lastOcrText = result.IsEmpty ? null : result.Text;
            await Dispatcher.InvokeAsync(() => window.ShowResult(result));
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Run OCR failed");
            MessageBox.Show("文字识别失败，请查看日志。", "OCR", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>剪贴板窗只在 AI 已启用时拿到回调；关闭 AI 时文字条目没有 AI 按钮。</summary>
    private Action<string>? ClipboardAiAction()
        => _currentSettings?.AiEnabled == true ? OpenAiClipboardWindow : null;

    private void OpenAiOcrWindow(string ocrText) => OpenAiTextWindow(ocrText, AiResultSource.Ocr);

    private void OpenAiClipboardWindow(string text) => OpenAiTextWindow(text, AiResultSource.Clipboard);

    /// <summary>AI 看图（DeepSeek 视觉）配置检查：复用文本 AI 的 Key/地址，另有独立开关。</summary>
    private bool EnsureAiVisionReady()
    {
        if (_aiVisionService == null) return false;
        if (_currentSettings?.AiEnabled != true)
        {
            MessageBox.Show("AI 助手未启用。\n请到 设置 → AI 助手 开启并保存。",
                "轻启 AI", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        if (_currentSettings?.AiVisionEnabled != true)
        {
            MessageBox.Show("AI 看图未启用。\n请到 设置 → AI 助手 → AI 看图 开启。",
                "轻启 AI", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        if (!_aiVisionService.HasSavedKey)
        {
            var result = MessageBox.Show(
                "尚未配置 DeepSeek API Key。\n\n请先在 设置 → AI 助手 填写 DeepSeek API Key 并保存。\n现在打开设置吗？",
                "轻启 AI", MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (result == MessageBoxResult.Yes) ShowSettings();
            return false;
        }
        return true;
    }

    /// <summary>用户点 OCR 结果窗「AI 看图」：确认后才把当前截图交给 DeepSeek 视觉 deepseek-flash。</summary>
    private void OpenAiVisionWindow(Ocr.OcrScreenshotImage screenshot)
    {
        try
        {
            if (screenshot is null || screenshot.Width <= 0 || screenshot.Height <= 0 ||
                screenshot.Bgra is null || screenshot.Bgra.Length == 0) return;
            if (!EnsureAiVisionReady()) return;
            var prepared = VisionImageEncoder.Prepare(screenshot.Bgra, screenshot.Width, screenshot.Height);
            var window = new AiVisionWindow(_aiVisionService!, prepared);
            window.Show();
            window.Activate();
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "Open AI vision window failed");
            MessageBox.Show("打开 AI 看图窗口失败：" + ex.Message, "轻启 AI",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>
    /// 截图工具栏「AI 识图」：用户选中某个内置任务/自定义提示词后直接发送当前选区截图给 DeepSeek 视觉。
    /// 「自由提问」只打开窗口（不自动发送），等待用户输入问题。
    /// </summary>
    private void OpenAiRecognizeWindow(ScreenshotAiRecognizeRequest request)
    {
        try
        {
            if (request is null || request.Width <= 0 || request.Height <= 0 ||
                request.Bgra is null || request.Bgra.Length == 0) return;
            _screenshotService?.HideAllOverlays();
            if (!EnsureAiVisionReady()) return;
            if (_aiVisionService == null) return;
            var prepared = VisionImageEncoder.Prepare(request.Bgra, request.Width, request.Height);
            var window = new AiVisionWindow(_aiVisionService, prepared, request.Choice);
            window.Show();
            window.Activate();
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "Open AI recognize window failed");
            MessageBox.Show("打开 AI 识图窗口失败：" + ex.Message, "轻启 AI",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>第三阶段：问题 + 用户勾选的少量上下文的单轮 AI 窗口。</summary>
    private void OpenAiContextWindow(string initialQuestion)
    {
        try
        {
            if (!EnsureAiReadyForText()) return;
            var snapshot = AiContextCollector.Capture(
                _currentSettings ?? new Settings(),
                _foregroundTracker?.LastForeground ?? IntPtr.Zero,
                _lastOcrText);
            // 主面板 Topmost=True；必须先收起它，否则从查询动作条打开的 AI 窗会被盖在背后。
            _mainWindow?.HidePalette();
            var window = new AiContextWindow(_aiChatService!, snapshot, initialQuestion ?? string.Empty);
            window.Show();
            window.Activate();
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "Open AI context window failed");
            MessageBox.Show("打开 AI 上下文窗口失败，请查看日志。", "轻启 AI",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>第四阶段：自然语言找文件（本地元数据索引返回结果；模型只负责解析筛选条件）。</summary>
    private void OpenAiFileSearchWindow(string initialQuery)
    {
        try
        {
            if (!EnsureAiReadyForText()) return;
            if (_fileSearchManager is null)
            {
                MessageBox.Show("文件索引服务尚未初始化，请稍后再试。", "轻启 AI",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            // 主面板 Topmost=True；先收起，避免新窗口被主面板盖住。
            _mainWindow?.HidePalette();
            var window = new AiFileSearchWindow(_aiChatService!, _fileSearchManager, initialQuery ?? string.Empty);
            window.Show();
            window.Activate();
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "Open AI file search window failed");
            MessageBox.Show("打开 AI 找文件窗口失败，请查看日志。", "轻启 AI",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>第六阶段：预览窗口当前文档的 AI 总结 / 关键要点 / 自由提问。</summary>
    private void OpenAiDocumentWindow(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                MessageBox.Show("文件不存在或已被移动。", "轻启 AI",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (!EnsureAiReadyForText()) return;
            // 预览窗口也是 Topmost；先收起主面板（会联动隐藏预览），再打开 AI 文档窗口。
            _mainWindow?.HidePalette();
            var window = new AiDocumentWindow(_aiChatService!, path);
            window.Show();
            window.Activate();
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "Open AI document window failed");
            MessageBox.Show("打开 AI 文档窗口失败，请查看日志。", "轻启 AI",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>AI 入口共用的配置检查；未启用/未配置 Key 时提示并返回 false。</summary>
    private bool EnsureAiReadyForText()
    {
        if (_aiChatService == null) return false;
        if (_currentSettings?.AiEnabled != true)
        {
            MessageBox.Show("AI 助手未启用。\n请到 设置 → AI 助手 开启并保存。",
                "轻启 AI", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        if (!_aiChatService.HasSavedKey)
        {
            var result = MessageBox.Show(
                "尚未配置 DeepSeek API Key。\n\n请先在 设置 → AI 助手 填写 API Key 并保存。\n现在打开设置吗？",
                "轻启 AI", MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (result == MessageBoxResult.Yes) ShowSettings();
            return false;
        }
        return true;
    }

    /// <summary>OCR / 剪贴板共用的 AI 入口：未配置 Key 时引导到设置 → AI；已配置才打开结果窗。</summary>
    private void OpenAiTextWindow(string sourceText, AiResultSource source)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(sourceText) || !EnsureAiReadyForText()) return;
            var window = new AiResultWindow(_aiChatService!, sourceText, source);
            window.Show();
            window.Activate();
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "Open AI window failed ({Source})", source);
            MessageBox.Show("打开 AI 窗口失败，请查看日志。", "轻启 AI",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Ctrl+G：文件对话框跳转到资源管理器当前目录（多窗口弹选择器；失败给气泡提示）</summary>
    private void OnFolderJumpHotkey()
    {
        try
        {
            // 先抓住前台对话框句柄（选择器会抢走前台，之后取不到）
            var dialog = FolderJumpService.GetActiveDialogHandle();
            if (dialog == IntPtr.Zero)
            {
                _trayService?.ShowInfo("轻启 · 文件对话框跳转", "请先打开「打开/另存为」对话框，再按 Ctrl+G");
                return;
            }

            // 多个资源管理器窗口 → 弹选择列表（z 序=最近使用在前）；单个直接跳
            var targets = FolderJumpService.GetExplorerPaths();
            if (targets.Count == 0)
            {
                _trayService?.ShowInfo("轻启 · 文件对话框跳转", "没有打开的资源管理器窗口（先打开目标文件夹）");
                return;
            }

            if (targets.Count == 1)
            {
                var error = FolderJumpService.TryJump(targets[0].Path, dialog);
                if (error != null)
                {
                    _logger.Information("Folder jump: {Reason}", error);
                    _trayService?.ShowInfo("轻启 · 文件对话框跳转", error);
                }

                return;
            }

            // 多窗口：选择器（失焦自动关；未选则不动对话框）
            _logger.Information("Folder jump picker: {Count} explorers, dialog=0x{Dialog:X}", targets.Count, dialog.ToInt64());
            var picker = new FolderJumpPicker(targets, dialog);
            picker.Show();
            picker.Activate();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Folder jump hotkey failed");
        }
    }

    /// <summary>选区扫码：识别到弹卡片；未识别到给轻提示</summary>
    private void RunQr(System.Drawing.Rectangle region)
    {
        if (_ocrService == null)
        {
            return;
        }

        try
        {
            var codes = _ocrService.DecodeQr(region);
            if (codes.Count == 0)
            {
                MessageBox.Show("未在选区中发现二维码。", "扫码", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var window = new Ocr.QrPromptWindow();
            window.ShowCodes(codes);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Run QR failed");
            MessageBox.Show("扫码失败，请查看日志。", "扫码", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
    private ForegroundWindowTracker? _foregroundTracker;
    private JsonRepository? _repository;
    private LauncherManager? _launcherManager;
    private FileSearchManager? _fileSearchManager;
    private SearchEngine? _searchEngine;
    private HiddenItemStore? _hiddenItemStore;
    private UsageStore? _usageStore;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            // 1. 数据目录 + 日志（设计 7.3：%APPDATA%\QuickPalette\logs\app-{yyyyMMdd}.log，滚动保留）
            // 健壮性：日志目录不可写时降级到 %TEMP%，仍失败则静默——日志问题绝不允许弄死启动
            var dataDir = ResolveWritableDataDir();
            _logger = CreateLoggerWithFallback(dataDir, out var logDir);

            // 2. 全局异常兜底（在任何业务代码之前挂上）
            InitGlobalExceptionHandlers();

            _logger.Information("=== 轻启启动 ===（日志目录：{LogDir}）", logDir);

            // 低完整性运行告警：常见于直接从 dist\ 等带「低」标签目录运行，
            // 强制完整性控制会封禁系统预览处理器（COM）的激活与渲染
            if (QuickPalette.Infrastructure.ProcessIntegrity.IsLowIntegrity())
            {
                _logger.Warning(
                    "检测到进程运行在低完整性级别（通常因直接从 dist 等带低标签目录启动）；" +
                    "系统预览处理器（COM）将无法工作，请改用安装版，或把整个程序目录复制到普通位置后运行");
            }

            // 3. 单实例检查
            _instanceLock = new SingleInstanceLock("QuickPalette", _logger);
            if (!_instanceLock.TryAcquire())
            {
                _logger.Warning("Another instance is already running");
                MessageBox.Show(UiText.T("app.running"), UiText.T("app.running.title"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            // 4. 初始化事件总线与仓储（目录级，几乎不失败）
            _eventBus = new EventBus(_logger);
            _repository = new JsonRepository(dataDir, _logger);

            // 5. 执行数据迁移 + 加载数据（失败降级：空列表继续跑，不崩、不覆盖用户数据）
            var degraded = false;
            var settings = new Settings();
            var apps = new List<AppItem>();
            try
            {
                var migrationEngine = new MigrationEngine(dataDir, _logger);
                await migrationEngine.MigrateAsync();
                settings = await _repository.GetAsync();
                apps = await _repository.GetAllAsync();
            }
            catch (Exception ex)
            {
                degraded = true;
                settings = new Settings();
                apps = new List<AppItem>();
                _logger.Error(ex, "Migration/data load failed, degrade to empty list");
            }

            // 6. 语言 + 主题（必须在任何窗口显示之前，否则首帧会闪浅色）
            UiText.SetLocale(settings.Locale);
            ApplyTheme(settings.Theme);
            _previewEnabled = settings.PreviewEnabled;
            _deepSeekSearchEnabled = settings.DeepSeekSearchEnabled;
            _currentSettings = settings;
            _aiChatService = new AiChatService(_repository.DataDirectory, _logger, () => _currentSettings ?? settings);
            _aiVisionService = new AiVisionService(_repository.DataDirectory, _logger, () => _currentSettings ?? settings);

            // 7. 检查是否首次运行
            if (!degraded && apps.Count == 0 && !File.Exists(Path.Combine(dataDir, "apps.json")))
            {
                _logger.Information("First run detected, showing welcome wizard");
                var firstRunWindow = new FirstRunWindow(_repository, new FilterService(settings), _logger, settings.Hotkey);
                firstRunWindow.ShowDialog();

                // 重新加载应用列表
                apps = await _repository.GetAllAsync();
            }

            // 8. 拼音补全（只补空值；存量数据补齐后一次性落盘）
            await EnsurePinyinAsync(apps, degraded);

            // 9. 初始化搜索引擎、隐藏/使用统计、文件搜索和启动器
            _searchEngine = new SearchEngine(settings.MaxResults);
            _hiddenItemStore = new HiddenItemStore(_repository.DataDirectory, _logger);
            _usageStore = new UsageStore(_repository.DataDirectory, _logger);
            _fileSearchManager = new FileSearchManager(_logger, settings.FileSearchEnabled);
            _launcherManager = new LauncherManager(_logger);

            // 10. 创建主窗口（先启动前台窗口跟踪：托盘"捕获窗口"要靠它记菜单弹出前的目标窗口）
            _foregroundTracker = new ForegroundWindowTracker(_logger);
            _foregroundTracker.Start();
            _mainWindow = new MainWindow(
                _searchEngine,
                _fileSearchManager,
                _eventBus,
                _logger,
                apps,
                _repository,
                _launcherManager,
                _hiddenItemStore,
                _usageStore,
                CreateHostActions());
            _mainWindow.ApplyIconTheme(settings.Theme);

            // 11. 初始化托盘（含"捕获当前窗口到轻启"）
            _trayService = new TrayService(
                _logger,
                () => _mainWindow?.ShowPalette(),
                () => ShowAddApp(),
                CaptureCurrentWindow,
                () => _screenshotService?.StartCapture(),
                ShowSettings,
                ExitApplication,
                showUsbAssistant: ShowUsbAssistantNow,
                showDemo: ShowDemoWindow);
            _trayService.SetTheme(settings.Theme);

            // 11b. 使用提示（2.1.0）：启动后自动弹出官方演示网页（提示窗勾选"不再自动显示"即停）
            if (settings.ShowDemoOnStartup)
            {
                Dispatcher.InvokeAsync(ShowDemoWindow);
            }

            // 12. 注册全局热键（任何异常都不允许中断启动——否则托盘/设置全没了）
            try
            {
                _hotkeyService = new HotkeyService(_logger);
                if (!_hotkeyService.TryRegisterHotkey(settings.Hotkey, OnHotkeyPressed, out var hotkeyError))
                {
                    _logger.Error("Failed to register hotkey: {Hotkey} ({Error})", settings.Hotkey, hotkeyError);
                    MessageBox.Show(
                        $"{string.Format(UiText.T("app.hotkey.conflict"), settings.Hotkey)}\n{hotkeyError}\n\n可在设置页重新录制热键。",
                        UiText.T("app.hotkey.conflict.title"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
                else
                {
                    _logger.Information("Hotkey registered: {Hotkey}", settings.Hotkey);
                }
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Hotkey init failed (continuing without global hotkey)");
                MessageBox.Show(
                    $"全局热键初始化失败：{ex.Message}\n可在设置页重新录制热键。",
                    UiText.T("app.hotkey.conflict.title"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            // 12b. 截图服务 + 截图全局热键（独立实例，失败不阻塞启动）
            _screenshotService = new ScreenshotService(_logger, settings);

            // 12b-2. 录屏编排（选区 → WGC 录制 → 细条条 → 编辑窗）
            _recordingService = new Recorder.RecordingService(_logger, settings);
            _screenshotService.RecordingRequested += region => _recordingService.Start(region);

            // 12b-3. 截图 OCR / 扫码（选区识别）
            _ocrService = new ScreenshotOcrService(_logger);
            _screenshotService.OcrRequested += region => _ = RunOcrAsync(region);
            _screenshotService.QrRequested += region => RunQr(region);
            _screenshotService.TranslationHandler =
                new ScreenshotTranslationService(_ocrService, _aiChatService!, _logger).TranslateAsync;
            _screenshotService.AiRecognizeRequested += OpenAiRecognizeWindow;

            // 12b-4. 文件对话框跳转（Ctrl+G，Pane 式）
            ApplyFolderJumpHotkey(settings.FolderJumpEnabled);

            // 12b-5. 剪贴板历史（P1：Alt+V 呼出，记录文字/图片/文件）
            // 注意：ContentRecorded 接线在 _linkAssistant 创建后进行（见下文）
            _clipboardHistoryStore = new ClipboardHistoryStore(_repository.DataDirectory, _logger);
            ApplyClipboardHotkey(settings.ClipboardHotkey, settings.ClipboardHistoryEnabled);
            ApplyDragDock(settings.DragDockEnabled);

            // 测试/运维入口：--record-test 直接录制一块区域（验证录制 UI/落盘）
            var argv = Environment.GetCommandLineArgs();
            _logger.Information("--record-test 检查: [{Args}]", string.Join(",", argv));
            if (argv.Any(a => string.Equals(a, "--record-test", StringComparison.OrdinalIgnoreCase)))
            {
                _logger.Information("--record-test 命中，启动测试录制（倒数3秒+录4秒后自动停止；故意用奇数尺寸回归）");
                Dispatcher.BeginInvoke(() => _recordingService!.Start(new System.Drawing.Rectangle(401, 301, 501, 299)));
                _ = Task.Run(async () =>
                {
                    await Task.Delay(8000); // 3s 倒数 + 4s 录制
                    await Dispatcher.InvokeAsync(() => _recordingService?.RequestStop());
                });
            }

            try
            {
                _screenshotHotkeyService = new HotkeyService(_logger);
                if (!_screenshotHotkeyService.TryRegisterHotkey(settings.ScreenshotHotkey, OnScreenshotHotkeyPressed, out var snapError))
                {
                    _logger.Warning("Screenshot hotkey failed: {Hotkey} ({Error})，可在设置·截图中更换",
                        settings.ScreenshotHotkey, snapError);
                }
                else
                {
                    _logger.Information("Screenshot hotkey registered: {Hotkey}", settings.ScreenshotHotkey);
                }
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Screenshot hotkey init failed (continuing without screenshot hotkey)");
            }

            // 12d. 中键轮盘（2.4.0，零钩子轮询：按住+移动唤出；FPS/CAD/浏览器等中键场景
            // 黑名单内置全覆盖 + 设置中可手动增删。失败不阻塞启动）
            try
            {
                _radialWheel = new RadialWheelService(
                    () => _currentSettings ?? settings,
                    _logger,
                    () => _mainWindow?.ShowPalette(),
                    ShowSettings,
                    () => _screenshotService?.StartCapture(),
                    ToggleRecordingForWheel,
                    ToggleClipboardHistory,
                    files => _clipboardHistoryStore?.Record("files", null, files, null, "轮盘投递"),
                    png => _clipboardHistoryStore?.Record("image", null, null, png, "轮盘截图"));
                _radialWheel.Start();
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "RadialWheel init failed");
            }

            // 12c. 工具箱：置顶窗口热键 + U盘小助手（失败不阻塞启动）
            try
            {
                if (settings.TopmostToolEnabled)
                {
                    _topmostHotkeyService = new HotkeyService(_logger);
                    if (_topmostHotkeyService.TryRegisterHotkey(settings.TopmostHotkey, OnTopmostHotkeyPressed, out var topErr))
                    {
                        _logger.Information("Topmost hotkey registered: {Hotkey}", settings.TopmostHotkey);
                    }
                    else
                    {
                        _logger.Warning("Topmost hotkey failed: {Hotkey} ({Error})，可在设置·工具箱中更换",
                            settings.TopmostHotkey, topErr);
                    }
                }

                if (settings.UsbAssistantEnabled)
                {
                    _usbMonitor = new UsbDriveMonitor(_logger);
                    _usbMonitor.DriveArrived += drive => Dispatcher.BeginInvoke(() => ShowUsbPrompt(drive));
                    _usbMonitor.Start();
                    Exit += (_, _) => _usbMonitor?.Dispose();

                    // 测试/运维入口：--usb-check 立即检测已插入的 U盘并提示
                    if (Environment.GetCommandLineArgs().Any(a => string.Equals(a, "--usb-check", StringComparison.OrdinalIgnoreCase)))
                    {
                        _usbMonitor.CheckNow();
                    }
                }

                // 小助手：链接助手（复制链接 → 右上角提示跳转）
                _linkAssistant = new LinkAssistantService(_logger);

            // 剪贴板历史接线（依赖 _linkAssistant，必须在其创建之后）
            _linkAssistant.ContentRecorded += (text, files, imagePng, source) =>
            {
                try
                {
                    // 排除列表（密码管理器等，设置里配置）
                    if (!string.IsNullOrWhiteSpace(source))
                    {
                        var excluded = (_currentSettings?.ClipboardExcludePrograms ?? new List<string>())
                            .Any(p => string.Equals(p.Trim(), source, StringComparison.OrdinalIgnoreCase));
                        if (excluded)
                        {
                            return;
                        }
                    }

                    var kind = imagePng != null ? "image" : files is { Count: > 0 } ? "files" : "text";
                    _clipboardHistoryStore?.Record(kind, text, files?.ToList(), imagePng, source);
                }
                catch (Exception ex)
                {
                    _logger.Warning(ex, "Clipboard history record failed");
                }
            };
                _linkAssistant.Start(settings);
                Exit += (_, _) => _linkAssistant?.Dispose();
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Toolbox init failed (continuing)");
            }

            if (degraded)
            {
                MessageBox.Show(
                    string.Format(UiText.T("app.start.degraded"), logDir),
                    UiText.T("app.start.degraded.title"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            _logger.Information("QuickPalette started successfully with {Count} apps", apps.Count);

            // 测试/运维入口：--settings 启动后直接打开设置页
            if (Environment.GetCommandLineArgs().Any(a => string.Equals(a, "--settings", StringComparison.OrdinalIgnoreCase)))
            {
                Dispatcher.BeginInvoke(ShowSettings);
            }

            // 测试/验收入口：--main-context-menu-shot 搜索后打开文件/应用结果的右键菜单并保存屏幕截图
            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--main-context-menu-shot", StringComparison.OrdinalIgnoreCase)))
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        await Task.Delay(1800);
                        if (_mainWindow == null) throw new InvalidOperationException("Main window not initialized");
                        _mainWindow.ShowPalette();
                        _mainWindow.SuspendAutoHide();
                        _mainWindow.SearchBox.Text = "pdf";
                        await Task.Delay(3000);
                        var count = _mainWindow.ResultCountForTest;
                        var fileHeaders = _mainWindow.OpenFirstContextMenuForTest(ResultKind.File);
                        await Task.Delay(700);
                        CaptureSettingsPage(_mainWindow, "qp_main_context_menu_file_shot.png");
                        _logger?.Information("main-context-menu-shot: results={Count} fileHeaders={Headers}",
                            count, string.Join(" | ", fileHeaders));
                        _mainWindow.CloseContextMenuForTest();
                        await Task.Delay(250);
                        var appHeaders = _mainWindow.OpenFirstContextMenuForTest(ResultKind.App);
                        await Task.Delay(700);
                        CaptureSettingsPage(_mainWindow, "qp_main_context_menu_app_shot.png");
                        _logger?.Information("main-context-menu-shot: appHeaders={Headers}",
                            string.Join(" | ", appHeaders));
                        _mainWindow.CloseContextMenuForTest();
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning(ex, "main-context-menu-shot failed");
                    }
                    finally
                    {
                        Shutdown();
                    }
                });
            }

            // 测试入口：--home-shot[-query=关键词] 唤起面板并渲染保存首页/搜索结果截图
            if (Environment.GetCommandLineArgs().Any(a => a.StartsWith("--home-shot", StringComparison.OrdinalIgnoreCase)))
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        await Task.Delay(1800);
                        _mainWindow?.ShowPalette();
                        _mainWindow?.SuspendAutoHide(); // 不失焦隐藏，保证渲染完整
                        // 可选：--home-shot-query=关键词 先搜索再渲染（验证搜索结果图标等）
                        var qArg = Environment.GetCommandLineArgs()
                            .FirstOrDefault(a => a.StartsWith("--home-shot-query=", StringComparison.OrdinalIgnoreCase));
                        if (qArg != null && _mainWindow != null)
                        {
                            _mainWindow.SearchBox.Text = qArg["--home-shot-query=".Length..];
                            await Task.Delay(2500); // 等搜索完成
                        }

                        await Task.Delay(1200);
                        if (_mainWindow != null)
                        {
                            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
                                Math.Max(1, (int)_mainWindow.ActualWidth),
                                Math.Max(1, (int)_mainWindow.ActualHeight),
                                96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                            rtb.Render(_mainWindow);
                            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "qp_home_shot.png");
                            using (var fs = new System.IO.FileStream(path, System.IO.FileMode.Create))
                            {
                                encoder.Save(fs);
                            }

                            _logger.Information("home-shot saved: {Path}", path);
                        }

                        // 留 20 秒真实可见窗口期（供真机屏幕抓拍验证 DWM 磨砂）
                        await Task.Delay(20000);
                    }
                    catch (Exception ex)
                    {
                        _logger.Warning(ex, "home-shot failed");
                    }
                    finally
                    {
                        Shutdown();
                    }
                });
            }

            // 测试入口：--settings-shot 打开设置并逐页渲染截图（2.7.0 设置页改造验证）
            if (Environment.GetCommandLineArgs().Any(a => a.Equals("--settings-shot", StringComparison.OrdinalIgnoreCase)))
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        await Task.Delay(1500);

                        // 无模态自建（ShowSettings 是 ShowDialog 会阻塞调度器；截图链需要继续跑）
                        var win = new SettingsWindow(_repository, _logger, _hotkeyService!, OnHotkeyPressed, _fileSearchManager!,
                            () => _mainWindow?.RefreshApps(),
                            onUsbCheckRequested: ShowUsbAssistantNow,
                    onSettingsApplied: () => _ = ReloadAndApplyAsync());
                        TrySetOwner(win);
                        win.Show();
                        await Task.Delay(1200);

                        var pageCount = win.NavList.Items.Count;
                        for (var i = 0; i < pageCount; i++)
                        {
                            win.NavList.SelectedIndex = i;
                            await Task.Delay(500);
                            CaptureSettingsPage(win, $"qp_settings_shot_{i}.png");

                            // 滚到底再拍一张（验证折叠区：Chip 组/黑名单等）——
                            // 取内容区最大的 ScrollViewer（第一个命中的是左侧导航的）
                            var svs = new List<System.Windows.Controls.ScrollViewer>();
                            CollectVisualDescendants(win, svs);
                            var sv = svs.OrderByDescending(s => s.ExtentHeight).FirstOrDefault();
                            if (sv != null)
                            {
                                sv.ScrollToVerticalOffset(sv.ExtentHeight * 0.5);
                                await Task.Delay(350);
                                CaptureSettingsPage(win, $"qp_settings_shot_{i}_mid.png");
                            }

                            sv?.ScrollToEnd();
                            await Task.Delay(350);
                            CaptureSettingsPage(win, $"qp_settings_shot_{i}_bottom.png");
                            sv?.ScrollToTop();
                        }

                        _logger.Information("settings-shot saved ({PageCount} pages)", pageCount);
                    }
                    catch (Exception ex)
                    {
                        _logger.Warning(ex, "settings-shot failed");
                    }
                    finally
                    {
                        Shutdown();
                    }
                });
            }

            // 测试/验收入口：--ai-shot / --ai-clipboard-shot 分别打开 OCR / 剪贴板 AI 窗口（只渲染 UI，不发送请求、不需要 Key）
            var aiShotArgs = Environment.GetCommandLineArgs();
            var aiClipboardShot = aiShotArgs.Any(a => a.Equals("--ai-clipboard-shot", StringComparison.OrdinalIgnoreCase));
            if (aiClipboardShot || aiShotArgs.Any(a => a.Equals("--ai-shot", StringComparison.OrdinalIgnoreCase)))
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        await Task.Delay(1200);
                        if (_aiChatService == null) throw new InvalidOperationException("AI service not initialized");
                        var sample = aiClipboardShot
                            ? "复制来的日志：\n[ERROR] Failed to connect to database at 10.0.0.12:5432\n" +
                              "Timeout after 30s. Check the connection string and firewall rules."
                            : "示例 OCR 文本：\nSystem.NullReferenceException: Object reference not set to an instance of an object.\n" +
                              "   在 QuickPalette.App.MainWindow.RefreshApps()\n请解释这段报错并给出排查建议。";
                        var win = new AiResultWindow(
                            _aiChatService, sample,
                            aiClipboardShot ? AiResultSource.Clipboard : AiResultSource.Ocr);
                        win.Show();
                        var sampleMarkdown =
                            "## 关键信息\n\n" +
                            "这段内容的核心是 **NullReferenceException**：代码访问了值为 `null` 的对象成员。\n\n" +
                            "### 可能原因\n" +
                            "- 启动时访问了尚未初始化的集合；\n" +
                            "- 数据绑定早于窗口初始化触发。\n\n" +
                            "### 建议排查\n" +
                            "1. 检查 `RefreshApps` 里的集合初始化顺序；\n" +
                            "2. 入口处加空值保护并记录来源。\n\n" +
                            "```csharp\nif (_apps == null) return;\n```\n\n" +
                            "| 项目 | 说明 |\n|---|---|\n| 异常类型 | NullReferenceException |\n| 涉及位置 | MainWindow.RefreshApps() |\n\n" +
                            "> 提示：这是用于 Markdown 渲染验收的示例回复，不是真实模型输出。";
                        win.ShowMarkdownForTest(sampleMarkdown);
                        await Task.Delay(800);
                        CaptureSettingsPage(win, aiClipboardShot ? "qp_ai_clipboard_shot.png" : "qp_ai_shot.png");
                        _logger?.Information("{Shot} saved", aiClipboardShot ? "ai-clipboard-shot" : "ai-shot");
                        win.Close();
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning(ex, "ai-shot failed");
                    }
                    finally
                    {
                        Shutdown();
                    }
                });
            }

            // 测试/验收入口：--clipboard-ai-shot 用临时剪贴板历史样本渲染中转窗（不读取、不修改真实历史）
            if (aiShotArgs.Any(a => a.Equals("--clipboard-ai-shot", StringComparison.OrdinalIgnoreCase)))
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    var shotDir = Path.Combine(Path.GetTempPath(), "qp-clipboard-ai-shot-" + Guid.NewGuid().ToString("N"));
                    try
                    {
                        await Task.Delay(1200);
                        var store = new ClipboardHistoryStore(shotDir, _logger);
                        store.Record("text",
                            "复制来的日志：[ERROR] Failed to connect to database at 10.0.0.12:5432；Timeout after 30s. 请帮我总结并给出下一步。",
                            null, null, "示例程序");
                        var win = new ClipboardHistoryWindow(store, _ => { });
                        win.Show();
                        await Task.Delay(800);
                        CaptureSettingsPage(win, "qp_clipboard_ai_shot.png");
                        _logger?.Information("clipboard-ai-shot saved");
                        win.Close();
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning(ex, "clipboard-ai-shot failed");
                    }
                    finally
                    {
                        try { Directory.Delete(shotDir, recursive: true); } catch { /* 忽略清理失败 */ }
                        Shutdown();
                    }
                });
            }

            // 测试/验收入口：--ai-context-shot 用固定样本快照渲染上下文提问窗（不读取真实剪贴板/窗口）
            if (aiShotArgs.Any(a => a.Equals("--ai-context-shot", StringComparison.OrdinalIgnoreCase)))
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        await Task.Delay(1200);
                        if (_aiChatService == null) throw new InvalidOperationException("AI service not initialized");
                        var snapshot = new AiContextSnapshot(
                            "复制来的日志：[ERROR] Failed to connect to database at 10.0.0.12:5432\nTimeout after 30s.",
                            false,
                            "Code.exe",
                            "Program.cs - Visual Studio Code",
                            "一段最近的 OCR 示例文本");
                        var win = new AiContextWindow(_aiChatService, snapshot, "这段日志说明什么？下一步怎么排查？");
                        win.Show();
                        win.ShowMarkdownForTest(
                            "## 结论\n\n这是 **数据库连接超时**，不是语法错误。\n\n" +
                            "### 建议排查\n" +
                            "1. 确认 `10.0.0.12:5432` 的数据库服务是否运行；\n" +
                            "2. 检查防火墙与连接池设置；\n" +
                            "3. 在应用侧增加超时日志。\n\n" +
                            "> 仅根据你勾选的上下文回答。");
                        await Task.Delay(800);
                        CaptureSettingsPage(win, "qp_ai_context_shot.png");
                        _logger?.Information("ai-context-shot saved");
                        win.Close();
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning(ex, "ai-context-shot failed");
                    }
                    finally
                    {
                        Shutdown();
                    }
                });
            }

            // 测试/验收入口：--ai-filefind-shot 用合成索引结果渲染“自然语言找文件”窗口（不读真实文件）
            if (aiShotArgs.Any(a => a.Equals("--ai-filefind-shot", StringComparison.OrdinalIgnoreCase)))
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        await Task.Delay(1200);
                        if (_aiChatService == null) throw new InvalidOperationException("AI service not initialized");
                        if (_fileSearchManager == null) throw new InvalidOperationException("File search not initialized");

                        var now = DateTime.UtcNow;
                        var root = @"D:\用户\文档\";
                        var entries = new[]
                        {
                            new Domain.Models.RawEntry("2026年Q4报告.pdf", 0, 101, 5, now.AddDays(-3).Ticks, false),
                            new Domain.Models.RawEntry("销售报告-上周.pdf", 0, 102, 5, now.AddDays(-5).Ticks, false),
                            new Domain.Models.RawEntry("旧报告.pdf", 0, 103, 5, now.AddDays(-40).Ticks, false),
                            new Domain.Models.RawEntry("季度报告.docx", 0, 104, 5, now.AddDays(-2).Ticks, false),
                            new Domain.Models.RawEntry("报告附件", 0, 105, 5, now.AddDays(-1).Ticks, true),
                        };
                        var engine = new Domain.Services.FileSearchEngine();
                        engine.LoadRaw(entries, new[] { root });
                        var query = new Domain.Models.FileMetadataQuery
                        {
                            NameKeywords = new[] { "报告" },
                            MatchAllNameKeywords = false,
                            Extensions = new[] { ".pdf" },
                            ModifiedAfterUtc = now.AddDays(-7)
                        };
                        var hits = engine.SearchMetadata(query, 200);

                        var win = new AiFileSearchWindow(_aiChatService, _fileSearchManager, "");
                        win.Show();
                        win.ShowPreviewForTest(
                            "上周改过的 pdf 报告",
                            hits,
                            "筛选：文件名含「报告」 · 类型 PDF · 修改时间 ≥ " +
                            now.AddDays(-7).ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
                            "本地规则解析（未调用 DeepSeek） · 找到 " + hits.Count + " 条",
                            query, expandEditor: true);
                        await Task.Delay(800);
                        CaptureSettingsPage(win, "qp_ai_filefind_shot.png");
                        _logger?.Information("ai-filefind-shot saved");
                        win.Close();
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning(ex, "ai-filefind-shot failed");
                    }
                    finally
                    {
                        Shutdown();
                    }
                });
            }

            // 验收辅助：--ai-filefind-live-shot 等真实本地索引就绪后跑一次“最近 7 天的 pdf”
            // （本地规则解析，不发网络请求；实际输出取决于本机索引）。
            if (aiShotArgs.Any(a => a.Equals("--ai-filefind-live-shot", StringComparison.OrdinalIgnoreCase)))
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        await Task.Delay(500);
                        if (_aiChatService == null) throw new InvalidOperationException("AI service not initialized");
                        if (_fileSearchManager == null) throw new InvalidOperationException("File search not initialized");
                        for (var i = 0; i < 80 && _fileSearchManager.Engine.Count == 0; i++) await Task.Delay(500);
                        if (_fileSearchManager.Engine.Count == 0) throw new InvalidOperationException("File index not ready");

                        var win = new AiFileSearchWindow(_aiChatService, _fileSearchManager, "最近 7 天的 pdf");
                        win.Show();
                        await Task.Delay(6000);
                        CaptureSettingsPage(win, "qp_ai_filefind_live_shot.png");
                        _logger?.Information("ai-filefind-live-shot saved; index={Count}", _fileSearchManager.Engine.Count);
                        win.Close();
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning(ex, "ai-filefind-live-shot failed");
                    }
                    finally
                    {
                        Shutdown();
                    }
                });
            }

            // 验收辅助：--ai-filefind-model-shot 用一条非离线高置信查询触发 DeepSeek → JSON 筛选链
            // （会使用已配置的 API Key 发一次小请求；仅验收用，不用于常规启动）。
            if (aiShotArgs.Any(a => a.Equals("--ai-filefind-model-shot", StringComparison.OrdinalIgnoreCase)))
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        await Task.Delay(500);
                        if (_aiChatService == null) throw new InvalidOperationException("AI service not initialized");
                        if (_fileSearchManager == null) throw new InvalidOperationException("File search not initialized");
                        for (var i = 0; i < 80 && _fileSearchManager.Engine.Count == 0; i++) await Task.Delay(500);

                        var win = new AiFileSearchWindow(_aiChatService, _fileSearchManager, "关于数据库设计的文档");
                        win.Show();
                        await Task.Delay(25000);
                        CaptureSettingsPage(win, "qp_ai_filefind_model_shot.png");
                        _logger?.Information("ai-filefind-model-shot saved; status={Status}; filter={Filter}",
                            win.StatusText.Text, win.FilterSummaryText.Text);
                        win.Close();
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning(ex, "ai-filefind-model-shot failed");
                    }
                    finally
                    {
                        Shutdown();
                    }
                });
            }

            // 回归辅助：--ai-filefind-fuzzy-shot 用用户报告的口语查询跑真实模型 + 真实索引，
            // 验证多个模糊关键词不会把只差一个词的匹配文件全部排除（会使用一次 DeepSeek 调用）。
            if (aiShotArgs.Any(a => a.Equals("--ai-filefind-fuzzy-shot", StringComparison.OrdinalIgnoreCase)))
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        await Task.Delay(1200);
                        if (_aiChatService == null) throw new InvalidOperationException("AI service not initialized");
                        if (_fileSearchManager == null) throw new InvalidOperationException("File search not initialized");
                        for (var i = 0; i < 80 && _fileSearchManager.Engine.Count == 0; i++) await Task.Delay(500);
                        var win = new AiFileSearchWindow(
                            _aiChatService, _fileSearchManager,
                            "帮我找一下我那个计算机设计大赛人工智能的那个证书PDF");
                        win.Show();
                        await Task.Delay(25000);
                        CaptureSettingsPage(win, "qp_ai_filefind_fuzzy_shot.png");
                        _logger?.Information("ai-filefind-fuzzy-shot saved; status={Status}; filter={Filter}",
                            win.StatusText.Text, win.FilterSummaryText.Text);
                        win.Close();
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning(ex, "ai-filefind-fuzzy-shot failed");
                    }
                    finally
                    {
                        Shutdown();
                    }
                });
            }

            // 测试/验收入口：--ai-filefind-preview-shot 用真实临时 Markdown 文件验证结果单击预览窗
            if (aiShotArgs.Any(a => a.Equals("--ai-filefind-preview-shot", StringComparison.OrdinalIgnoreCase)))
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    var tempDir = Path.Combine(Path.GetTempPath(), "qp-ai-filefind-preview-" + Guid.NewGuid().ToString("N"));
                    AiFileSearchWindow? win = null;
                    try
                    {
                        await Task.Delay(1200);
                        if (_aiChatService == null) throw new InvalidOperationException("AI service not initialized");
                        if (_fileSearchManager == null) throw new InvalidOperationException("File search not initialized");
                        Directory.CreateDirectory(tempDir);
                        var samplePath = Path.Combine(tempDir, "备份说明.md");
                        await File.WriteAllTextAsync(samplePath,
                            "# 夜间备份说明\n\n每天凌晨两点把数据库压缩归档到独立硬盘。\n\n- 保留最近十天的快照\n");
                        var engine = new Domain.Services.FileSearchEngine();
                        engine.LoadRaw(new[]
                        {
                            new Domain.Models.RawEntry("备份说明.md", 0, 101, 5, DateTime.UtcNow.Ticks, false)
                        }, new[] { tempDir + "\\" });
                        var query = new Domain.Models.FileMetadataQuery
                        {
                            NameKeywords = new[] { "备份" },
                            MatchAllNameKeywords = false,
                            Extensions = new[] { ".md" }
                        };
                        var hits = engine.SearchMetadata(query, 20);
                        win = new AiFileSearchWindow(_aiChatService, _fileSearchManager, "");
                        win.Show();
                        win.ShowPreviewForTest(
                            "备份 md", hits,
                            "筛选：文件名含「备份」 · 类型 MD",
                            "本地规则解析（未调用 DeepSeek） · 找到 " + hits.Count + " 条",
                            query);
                        win.ShowPreviewForTest(hits[0].Entry);
                        await Task.Delay(1700);
                        CaptureSettingsPage(win, "qp_ai_filefind_preview_shot.png");
                        if (win.PreviewWindowForTest is { } preview)
                        {
                            CaptureSettingsPage(preview, "qp_ai_filefind_preview_window_shot.png");
                            _logger?.Information("ai-filefind-preview-shot saved; preview={Preview}", preview.Title);
                        }
                        else
                        {
                            _logger?.Warning("ai-filefind-preview-shot: preview window was not created");
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning(ex, "ai-filefind-preview-shot failed");
                    }
                    finally
                    {
                        try { win?.Close(); } catch { /* 忽略 */ }
                        try { Directory.Delete(tempDir, recursive: true); } catch { /* 忽略清理失败 */ }
                        Shutdown();
                    }
                });
            }

            // 回归辅助：--ai-filefind-handler-preview-shot 通过环境变量 QP_AI_PREVIEW_TEST_FILE
            // 指定一个真实文件（如 xlsx），验证系统预览处理器在 AI 找文件窗旁的预览稳定性。
            if (aiShotArgs.Any(a => a.Equals("--ai-filefind-handler-preview-shot", StringComparison.OrdinalIgnoreCase)))
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    AiFileSearchWindow? win = null;
                    try
                    {
                        await Task.Delay(1200);
                        if (_aiChatService == null) throw new InvalidOperationException("AI service not initialized");
                        if (_fileSearchManager == null) throw new InvalidOperationException("File search not initialized");
                        var testFile = Environment.GetEnvironmentVariable("QP_AI_PREVIEW_TEST_FILE");
                        if (string.IsNullOrWhiteSpace(testFile) || !File.Exists(testFile))
                            throw new InvalidOperationException("QP_AI_PREVIEW_TEST_FILE is missing or not found");
                        var dir = Path.GetDirectoryName(testFile)!;
                        var name = Path.GetFileName(testFile);
                        var ext = Path.GetExtension(testFile);
                        var engine = new Domain.Services.FileSearchEngine();
                        engine.LoadRaw(new[]
                        {
                            new Domain.Models.RawEntry(name, 0, 101, 5, File.GetLastWriteTimeUtc(testFile).Ticks, false)
                        }, new[] { dir.TrimEnd('\\') + "\\" });
                        var query = new Domain.Models.FileMetadataQuery
                        {
                            Extensions = new[] { ext },
                            MatchAllNameKeywords = false
                        };
                        var hits = engine.SearchMetadata(query, 20);
                        if (hits.Count == 0) throw new InvalidOperationException("No synthetic hit for test file");
                        win = new AiFileSearchWindow(_aiChatService, _fileSearchManager, "");
                        win.Show();
                        win.ShowPreviewForTest("表格预览测试", hits, "筛选：类型 " + ext,
                            "测试 · 找到 " + hits.Count + " 条", query);
                        win.ShowPreviewForTest(hits[0].Entry);
                        await Task.Delay(6000);
                        _logger?.Information(
                            "ai-filefind-handler-preview-shot: previewVisible={Visible} previewActive={Active}",
                            win.PreviewWindowForTest?.IsVisible, win.PreviewWindowForTest?.IsActive);
                        if (win.PreviewWindowForTest is { } preview)
                            CaptureSettingsPage(preview, "qp_ai_filefind_handler_preview_window_shot.png");
                        CaptureSettingsPage(win, "qp_ai_filefind_handler_preview_shot.png");
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning(ex, "ai-filefind-handler-preview-shot failed");
                    }
                    finally
                    {
                        try { win?.Close(); } catch { /* 忽略 */ }
                        Shutdown();
                    }
                });
            }

            // 测试/验收入口：--ai-document-shot 用临时 Markdown 文件验证单文档提取与窗口渲染（不发起网络请求）
            if (aiShotArgs.Any(a => a.Equals("--ai-document-shot", StringComparison.OrdinalIgnoreCase)))
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    var samplePath = Path.Combine(Path.GetTempPath(), "qp-ai-document-shot-" + Guid.NewGuid().ToString("N") + ".md");
                    try
                    {
                        await Task.Delay(1200);
                        if (_aiChatService == null) throw new InvalidOperationException("AI service not initialized");
                        await File.WriteAllTextAsync(samplePath,
                            "# 夜间备份说明\n\n每天凌晨两点把数据库压缩归档到独立硬盘。\n\n" +
                            "- 保留最近十天的快照\n- 增量备份只保存变化的页面\n- 旧备份自动清理\n");
                        var win = new AiDocumentWindow(_aiChatService, samplePath);
                        win.Show();
                        await Task.Delay(1500);
                        win.ShowMarkdownForTest(
                            "## 摘要\n\n这是一份 **夜间备份说明**，核心是每天把数据库归档到独立硬盘。\n\n" +
                            "### 关键要点\n" +
                            "1. 每天凌晨两点执行压缩备份；\n" +
                            "2. 快照保留十天，增量备份只记录变化页面；\n" +
                            "3. 旧备份会自动清理。\n\n" +
                            "> 文档提取状态：" + win.FileMetaText.Text);
                        await Task.Delay(800);
                        CaptureSettingsPage(win, "qp_ai_document_shot.png");
                        _logger?.Information("ai-document-shot saved; meta={Meta}", win.FileMetaText.Text);
                        win.Close();
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning(ex, "ai-document-shot failed");
                    }
                    finally
                    {
                        try { if (File.Exists(samplePath)) File.Delete(samplePath); } catch { /* 忽略清理失败 */ }
                        Shutdown();
                    }
                });
            }

            // 验收辅助：--ai-document-model-shot 对临时文档真实发送一次“总结全文”请求（消耗一次 DeepSeek 调用）
            if (aiShotArgs.Any(a => a.Equals("--ai-document-model-shot", StringComparison.OrdinalIgnoreCase)))
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    var samplePath = Path.Combine(Path.GetTempPath(), "qp-ai-document-model-" + Guid.NewGuid().ToString("N") + ".md");
                    try
                    {
                        await Task.Delay(1200);
                        if (_aiChatService == null) throw new InvalidOperationException("AI service not initialized");
                        await File.WriteAllTextAsync(samplePath,
                            "# 夜间备份说明\n\n每天凌晨两点把数据库压缩归档到独立硬盘。\n\n" +
                            "- 保留最近十天的快照\n- 增量备份只保存变化的页面\n- 旧备份自动清理\n");
                        var win = new AiDocumentWindow(_aiChatService, samplePath);
                        win.Show();
                        for (var i = 0; i < 80 && !win.SendButton.IsEnabled; i++) await Task.Delay(100);
                        if (!win.SendButton.IsEnabled)
                            throw new InvalidOperationException("Document extraction did not become ready: " + win.StatusText.Text);
                        win.StartSendForTest();
                        for (var i = 0; i < 600 && win.StatusText.Text == "正在请求 DeepSeek…"; i++) await Task.Delay(100);
                        await Task.Delay(500);
                        CaptureSettingsPage(win, "qp_ai_document_model_shot.png");
                        _logger?.Information("ai-document-model-shot saved; status={Status}", win.StatusText.Text);
                        win.Close();
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning(ex, "ai-document-model-shot failed");
                    }
                    finally
                    {
                        try { if (File.Exists(samplePath)) File.Delete(samplePath); } catch { /* 忽略清理失败 */ }
                        Shutdown();
                    }
                });
            }

            // 测试/验收入口：--screenshot-translation-shot 用合成英文报错截图跑完整个截图翻译流程
            // （真实 OCR + 已保存 DeepSeek Key 的文本翻译；不读取真实屏幕）。
            if (aiShotArgs.Any(a => a.Equals("--screenshot-translation-shot", StringComparison.OrdinalIgnoreCase)))
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    OverlayWindow? overlay = null;
                    try
                    {
                        await Task.Delay(1200);
                        if (_logger == null || _screenshotService == null)
                            throw new InvalidOperationException("Screenshot service not initialized");
                        var monitors = QuickPalette.Screenshot.Capture.ScreenCaptureService.GetMonitors();
                        if (monitors.Count == 0) throw new InvalidOperationException("No monitor");
                        overlay = new OverlayWindow(_logger)
                        {
                            TranslationHandler = _screenshotService.TranslationHandler
                        };
                        var config = new OverlayWindow.OverlayConfig(
                            SmartSelectEnabled: false,
                            DefaultTool: QuickPalette.Screenshot.Model.AnnotationKind.Rectangle,
                            DefaultColor: QuickPalette.Screenshot.Model.RgbaColor.Default,
                            DefaultWidth: 3,
                            MosaicGranularity: 12,
                            ColorFormat: QuickPalette.Screenshot.Model.ColorFormatKind.Hex);
                        overlay.PrepareExternal(CreateTranslationSampleImage(), monitors[0], config);
                        overlay.Show();
                        await Task.Delay(900);
                        await overlay.TriggerTranslationForTestAsync();
                        await Task.Delay(700);
                        CaptureSettingsPage(overlay, "qp_screenshot_translation_shot.png");
                        using (var fs = new FileStream(Path.Combine(Path.GetTempPath(),
                                   "qp_screenshot_translation_composite.png"), FileMode.Create))
                        {
                            var encoder = new PngBitmapEncoder();
                            encoder.Frames.Add(BitmapFrame.Create(overlay.RenderCompositeForTest()));
                            encoder.Save(fs);
                        }
                        _logger.Information("screenshot-translation-shot: blocks={Blocks}",
                            overlay.TranslationBlockCount);
                        overlay.Close();
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning(ex, "screenshot-translation-shot failed");
                        try { overlay?.Close(); } catch { }
                    }
                    finally
                    {
                        Shutdown();
                    }
                });
            }

            // 测试/验收入口：--ai-vision-shot 用合成报错截图渲染 AI 看图窗口（不调用网络、不读取真实截图）。
            // --ai-recognize-shot：合成截图 → AI 识图弹出菜单（含临时自定义选项）→ 自定义选项真实调用 DeepSeek 视觉
            // → 结果窗；同时验证 OCR / 文档下拉框读取同一份自定义选项（仅内存，不写 settings.json）。
            if (aiShotArgs.Any(a => a.Equals("--ai-recognize-shot", StringComparison.OrdinalIgnoreCase)))
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    OverlayWindow? overlay = null;
                    AiVisionWindow? resultWindow = null;
                    var originalCustom = _currentSettings?.AiCustomPrompts;
                    try
                    {
                        await Task.Delay(1200);
                        if (_logger == null || _currentSettings == null || _aiVisionService == null || _aiChatService == null)
                            throw new InvalidOperationException("AI services not initialized");
                        _currentSettings.AiCustomPrompts = new List<AiCustomPrompt>
                        {
                            new()
                            {
                                Name = "解释图中代码",
                                Prompt = "假如你是一名资深程序员，请解释这张截图里的代码含义、潜在 bug 和改进建议。"
                            },
                            new()
                            {
                                Name = "找出报错原因",
                                Prompt = "请找出截图里的报错信息，解释原因并给出排查步骤。"
                            }
                        };
                        var monitors = QuickPalette.Screenshot.Capture.ScreenCaptureService.GetMonitors();
                        if (monitors.Count == 0) throw new InvalidOperationException("No monitor");
                        overlay = new OverlayWindow(_logger)
                        {
                            CustomPromptsProvider = () => QuickPalette.Domain.Services.AiCustomPromptSanitizer.Normalize(
                                _currentSettings?.AiCustomPrompts)
                        };
                        ScreenshotAiRecognizeRequest? captured = null;
                        overlay.AiRecognizeRequested += request => captured = request;
                        var config = new OverlayWindow.OverlayConfig(
                            SmartSelectEnabled: false,
                            DefaultTool: QuickPalette.Screenshot.Model.AnnotationKind.Rectangle,
                            DefaultColor: QuickPalette.Screenshot.Model.RgbaColor.Default,
                            DefaultWidth: 3,
                            MosaicGranularity: 12,
                            ColorFormat: QuickPalette.Screenshot.Model.ColorFormatKind.Hex);
                        overlay.PrepareExternal(CreateTranslationSampleImage(), monitors[0], config);
                        overlay.Show();
                        await Task.Delay(800);
                        overlay.ShowAiRecognizeMenuForTest();
                        await Task.Delay(700);
                        CaptureSettingsPage(overlay, "qp_ai_recognize_menu_shot.png");
                        _logger.Information("ai-recognize-menu-shot: custom options={Count}",
                            _currentSettings.AiCustomPrompts.Count);
                        overlay.CloseAiRecognizeMenuForTest();
                        await Task.Delay(300);
                        overlay.TriggerAiRecognizeForTest(AiVisionChoice.FromCustom(_currentSettings.AiCustomPrompts[1]));
                        await Task.Delay(300);
                        if (captured == null) throw new InvalidOperationException("No AI recognize request captured");
                        _logger.Information("ai-recognize-shot: captured {Width}x{Height} choice={Label} custom={Custom}",
                            captured.Width, captured.Height, captured.Choice.Label, captured.Choice.IsCustom);
                        var prepared = VisionImageEncoder.Prepare(captured.Bgra, captured.Width, captured.Height);
                        resultWindow = new AiVisionWindow(_aiVisionService, prepared, captured.Choice);
                        overlay.Close();
                        overlay = null;
                        resultWindow.Show();
                        for (var i = 0; i < 400 && resultWindow.StatusText.Text.StartsWith("正在", StringComparison.Ordinal); i++)
                            await Task.Delay(100);
                        await Task.Delay(500);
                        CaptureSettingsPage(resultWindow, "qp_ai_recognize_result_shot.png");
                        _logger.Information("ai-recognize-shot: result status={Status} labels={Labels}",
                            resultWindow.StatusText.Text, string.Join(" | ", resultWindow.TaskLabelsForTest));
                        resultWindow.Close();
                        resultWindow = null;

                        var ocrWin = new AiResultWindow(_aiChatService, "示例 OCR 文本：Update failed. Retry or Cancel.");
                        ocrWin.Show();
                        await Task.Delay(300);
                        _logger.Information("ai-recognize-shot: OCR dropdown labels={Labels}",
                            string.Join(" | ", ocrWin.TaskLabelsForTest));
                        ocrWin.Close();
                        await Task.Delay(200);

                        var docPath = Path.Combine(Path.GetTempPath(), "qp_ai_custom_prompt_doc.txt");
                        await File.WriteAllTextAsync(docPath, "示例文档：夜间备份说明。每天凌晨两点把数据库压缩归档到独立硬盘。");
                        var docWin = new AiDocumentWindow(_aiChatService, docPath);
                        docWin.Show();
                        await Task.Delay(1200);
                        _logger.Information("ai-recognize-shot: doc dropdown labels={Labels}",
                            string.Join(" | ", docWin.TaskLabelsForTest));
                        CaptureSettingsPage(docWin, "qp_ai_document_custom_shot.png");
                        docWin.Close();
                        try { File.Delete(docPath); } catch { }
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning(ex, "ai-recognize-shot failed");
                    }
                    finally
                    {
                        try { overlay?.Close(); } catch { }
                        try { resultWindow?.Close(); } catch { }
                        if (_currentSettings != null)
                            _currentSettings.AiCustomPrompts = originalCustom ?? new List<AiCustomPrompt>();
                        Shutdown();
                    }
                });
            }

            // 测试/验收入口：--ai-custom-prompt-settings-shot 渲染 设置 → AI 助手 的自定义选项管理卡片（仅内存样本）。
            if (aiShotArgs.Any(a => a.Equals("--ai-custom-prompt-settings-shot", StringComparison.OrdinalIgnoreCase)))
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        await Task.Delay(1200);
                        var win = new SettingsWindow(_repository, _logger, _hotkeyService!, OnHotkeyPressed, _fileSearchManager!,
                            () => _mainWindow?.RefreshApps(),
                            onUsbCheckRequested: ShowUsbAssistantNow,
                            onSettingsApplied: () => _ = ReloadAndApplyAsync());
                        TrySetOwner(win);
                        win.Show();
                        await Task.Delay(1500);
                        var aiIndex = win.MainTabs.Items.IndexOf(win.TabAiItem);
                        if (aiIndex >= 0) win.NavList.SelectedIndex = aiIndex;
                        await Task.Delay(500);
                        win.SeedAiCustomPromptsForTest(new[]
                        {
                            new AiCustomPrompt
                            {
                                Name = "解释图中代码",
                                Prompt = "假如你是一名资深程序员，请解释这张截图里的代码含义、潜在 bug 和改进建议。"
                            },
                            new AiCustomPrompt
                            {
                                Name = "找出报错原因",
                                Prompt = "请找出截图里的报错信息，解释原因并给出排查步骤。"
                            }
                        });
                        win.AiCustomPromptNameBox.Text = "解释图中代码";
                        win.AiCustomPromptTextBox.Text = "假如你是一名资深程序员，请解释这张截图里的代码含义、潜在 bug 和改进建议。";
                        win.AiCustomPromptList.BringIntoView();
                        await Task.Delay(500);
                        CaptureSettingsPage(win, "qp_ai_custom_prompt_settings_shot.png");
                        _logger?.Information("ai-custom-prompt-settings-shot saved");
                        win.Close();
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning(ex, "ai-custom-prompt-settings-shot failed");
                    }
                    finally
                    {
                        Shutdown();
                    }
                });
            }

            // 测试/验收入口：--ai-vision-shot 用合成报错截图渲染 AI 看图窗口（不调用网络、不读取真实截图）。
            // 追加 --ai-vision-model-shot 时用当前已保存的 DeepSeek Key 真实请求一次 deepseek-flash（会消耗少量 token）。
            if (aiShotArgs.Any(a => a.Equals("--ai-vision-shot", StringComparison.OrdinalIgnoreCase)))
            {
                var liveModelShot = aiShotArgs.Any(a => a.Equals("--ai-vision-model-shot", StringComparison.OrdinalIgnoreCase));
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        await Task.Delay(1200);
                        if (_aiVisionService == null) throw new InvalidOperationException("Vision service not initialized");
                        var visual = new System.Windows.Media.DrawingVisual();
                        using (var dc = visual.RenderOpen())
                        {
                            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x23, 0x2A)), null, new Rect(0, 0, 800, 420));
                            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x35, 0x3A, 0x45)), null, new Rect(36, 36, 728, 348));
                            var text = new FormattedText(
                                "数据库连接失败\n\nERROR: connection timeout after 30s\n\n请检查 10.0.0.12:5432 与防火墙设置",
                                CultureInfo.GetCultureInfo("zh-CN"),
                                FlowDirection.LeftToRight,
                                new Typeface("Microsoft YaHei UI"),
                                24,
                                Brushes.White,
                                1.0);
                            dc.DrawText(text, new Point(68, 78));
                        }
                        var bitmap = new RenderTargetBitmap(800, 420, 96, 96, PixelFormats.Pbgra32);
                        bitmap.Render(visual);
                        var stride = 800 * 4;
                        var pixels = new byte[stride * 420];
                        bitmap.CopyPixels(pixels, stride, 0);
                        var prepared = VisionImageEncoder.Prepare(pixels, 800, 420);
                        var win = new AiVisionWindow(_aiVisionService, prepared);
                        win.Show();
                        if (liveModelShot)
                        {
                            win.StatusText.Text = "正在请求 DeepSeek 视觉…";
                            var response = await _aiVisionService.CompleteVisionAsync(
                                prepared.JpegBytes, QuickPalette.AI.Prompts.VisionAiTask.Explain);
                            if (response.Success)
                            {
                                win.ShowMarkdownForTest(response.Content);
                            }
                            else
                            {
                                win.StatusText.Text = response.ErrorMessage;
                            }
                            await Task.Delay(800);
                            CaptureSettingsPage(win, "qp_ai_vision_model_shot.png");
                            _logger?.Information("ai-vision-model-shot: success={Success} kind={Kind} status={Status} chars={Chars}",
                                response.Success, response.ErrorKind, response.StatusCode, response.Content.Length);
                        }
                        else
                        {
                            win.ShowMarkdownForTest(
                                "## 报错含义\n\n截图显示的是 **数据库连接超时**：应用在 30 秒内没有连上 `10.0.0.12:5432`。\n\n" +
                                "### 建议排查\n" +
                                "1. 确认目标主机上的数据库服务正在运行；\n" +
                                "2. 检查 5432 端口是否被防火墙放行；\n" +
                                "3. 核对连接地址、端口、账号与超时配置。\n\n" +
                                "> 这是用于 UI 验收的示例回复，不是真实模型输出。");
                            await Task.Delay(800);
                            CaptureSettingsPage(win, "qp_ai_vision_shot.png");
                            _logger?.Information("ai-vision-shot saved; image={Meta}", win.ImageMetaText.Text);
                        }
                        win.Close();
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning(ex, "ai-vision-shot failed");
                    }
                    finally
                    {
                        Shutdown();
                    }
                });
            }

            // 测试/验收入口：--preview-ai-button-shot 预览窗口内显示「AI 解读」入口（不发起网络请求）
            if (aiShotArgs.Any(a => a.Equals("--ocr-vision-button-shot", StringComparison.OrdinalIgnoreCase)))
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        await Task.Delay(1200);
                        var win = new Ocr.OcrResultWindow(aiAvailable: true, visionAvailable: true);
                        win.SetSourceImage(new byte[640 * 360 * 4], 640, 360);
                        win.ShowResult(new QuickPalette.Ocr.OcrTextResult(
                            "数据库连接失败\nERROR: connection timeout after 30s",
                            new[] { "数据库连接失败", "ERROR: connection timeout after 30s" },
                            Array.Empty<QuickPalette.Ocr.OcrLineBox>(),
                            "Windows OCR",
                            TimeSpan.FromMilliseconds(420)));
                        await Task.Delay(600);
                        CaptureSettingsPage(win, "qp_ocr_vision_button_shot.png");
                        _logger?.Information("ocr-vision-button-shot saved; AI={Ai} vision={Vision}",
                            win.AiButton.Visibility, win.AiVisionButton.Visibility);
                        win.Close();
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning(ex, "ocr-vision-button-shot failed");
                    }
                    finally
                    {
                        Shutdown();
                    }
                });
            }

            if (aiShotArgs.Any(a => a.Equals("--preview-ai-button-shot", StringComparison.OrdinalIgnoreCase)))
            {
                _ = Dispatcher.InvokeAsync(async () =>
                {
                    var samplePath = Path.Combine(Path.GetTempPath(), "qp-preview-ai-shot-" + Guid.NewGuid().ToString("N") + ".md");
                    PreviewWindow? preview = null;
                    try
                    {
                        await Task.Delay(1200);
                        if (_mainWindow is null) throw new InvalidOperationException("Main window not initialized");
                        await File.WriteAllTextAsync(samplePath, "# 备份说明\n\n每天凌晨把数据库压缩归档到独立硬盘。\n");
                        _mainWindow.ShowPalette();
                        preview = new PreviewWindow();
                        preview.SetDeactivatedHandler(() => { });
                        preview.SetAiDocumentHandler(_ => { }, () => true);
                        preview.ShowPreview(samplePath, "备份说明.md", "Markdown", _mainWindow);
                        await Task.Delay(1800);
                        CaptureSettingsPage(preview, "qp_ai_preview_button_shot.png");
                        _logger?.Information("preview-ai-button-shot saved");
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warning(ex, "preview-ai-button-shot failed");
                    }
                    finally
                    {
                        try { preview?.HidePreview(); preview?.Close(); } catch { /* 忽略 */ }
                        try { _mainWindow?.HidePalette(); } catch { /* 忽略 */ }
                        try { if (File.Exists(samplePath)) File.Delete(samplePath); } catch { /* 忽略清理失败 */ }
                        Shutdown();
                    }
                });
            }
        }
        catch (Exception ex)
        {
            // 兜底：启动期任何异常都记日志并体面退出，不裸崩
            _logger?.Fatal(ex, "Startup failed");
            MessageBox.Show(
                $"启动失败：{ex.Message}\n详见日志目录。",
                UiText.T("app.start.degraded.title"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown();
        }
    }

    #region 启动健壮性：日志/数据目录降级

    /// <summary>
    /// 数据目录：%APPDATA%\QuickPalette，不可写（权限/重定向/受控环境）时降级 %TEMP%\QuickPalette。
    /// 任何情况下都不抛异常。
    /// </summary>
    private static string ResolveWritableDataDir()
    {
        foreach (var dir in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QuickPalette"),
                     Path.Combine(Path.GetTempPath(), "QuickPalette"),
                 })
        {
            try
            {
                Directory.CreateDirectory(dir);
                var probe = Path.Combine(dir, ".write-probe");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return dir;
            }
            catch
            {
                // 尝试下一个候选目录
            }
        }
        return Path.Combine(Path.GetTempPath(), "QuickPalette");
    }

    /// <summary>
    /// 日志初始化：目录不可写时逐级降级（数据目录 → %TEMP% → 静默），
    /// 日志问题绝不允许让应用启动失败。
    /// </summary>
    private static Serilog.ILogger CreateLoggerWithFallback(string dataDir, out string logDir)
    {
        foreach (var dir in new[]
                 {
                     Path.Combine(dataDir, "logs"),
                     Path.Combine(Path.GetTempPath(), "QuickPalette", "logs"),
                 })
        {
            try
            {
                Directory.CreateDirectory(dir);
                var logger = new LoggerConfiguration()
                    .WriteTo.Console()
                    .WriteTo.File(
                        Path.Combine(dir, "app-.log"),
                        rollingInterval: RollingInterval.Day,
                        retainedFileCountLimit: 7)
                    .CreateLogger();
                Log.Logger = logger;
                logDir = dir;
                return logger;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Log init failed at {dir}: {ex.Message}");
            }
        }

        logDir = "（日志不可用）";
        var silent = new LoggerConfiguration().CreateLogger();
        Log.Logger = silent;
        return silent;
    }

    #endregion

    #region 全局异常兜底

    private void InitGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
    }

    /// <summary>UI 线程未处理异常：记日志、标记已处理，非致命不退出</summary>
    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _logger?.Error(e.Exception, "Unhandled dispatcher exception");
        e.Handled = true;
    }

    /// <summary>未观察任务异常：记日志，不让终结器线程把进程带走</summary>
    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _logger?.Error(e.Exception, "Unobserved task exception");
        e.SetObserved();
    }

    /// <summary>AppDomain 未处理异常：尽力记日志并落盘（CLR 即将终止时无法阻止）</summary>
    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        _logger?.Fatal(e.ExceptionObject as Exception,
            "Unhandled AppDomain exception (terminating={Terminating})", e.IsTerminating);
        Log.CloseAndFlush();
    }

    #endregion

    private void OnHotkeyPressed()
    {
        try
        {
            if (_mainWindow?.IsVisible == true)
            {
                _mainWindow.HidePalette();
            }
            else
            {
                _mainWindow?.ShowPalette();
            }
        }
        catch (Exception ex)
        {
            _logger?.Error(ex, "Hotkey toggle failed");
        }
    }

    /// <summary>命令模式/主面板需要的宿主能力</summary>
    private PaletteHostActions CreateHostActions() => new()
    {
        OpenSettings = ShowSettings,
        OpenImportWizard = ShowImportWizard,
        ShowAddApp = ShowAddApp,
        SwitchTheme = SwitchTheme,
        BackupNow = BackupNow,
        CaptureCurrentWindow = CaptureCurrentWindow,
        TakeScreenshot = () => _screenshotService?.StartCapture(),
        IsPreviewEnabled = () => _previewEnabled,
        IsDeepSeekSearchEnabled = () => _deepSeekSearchEnabled,
        IsAiEnabled = () => _currentSettings?.AiEnabled == true,
        OpenAiContext = OpenAiContextWindow,
        OpenAiFileSearch = OpenAiFileSearchWindow,
        OpenAiDocument = OpenAiDocumentWindow,
        AddToClipboardShelf = AddPathsToClipboardShelf,
        GetSettings = () => _currentSettings ?? new Settings()
    };

    /// <summary>注册/注销 Ctrl+G 文件对话框跳转热键（设置热更新）</summary>
    private void ApplyFolderJumpHotkey(bool enabled)
    {
        try
        {
            if (!enabled)
            {
                _folderJumpHotkeyService?.Dispose();
                _folderJumpHotkeyService = null;
                return;
            }

            if (_folderJumpHotkeyService != null)
            {
                return;
            }

            _folderJumpHotkeyService = new HotkeyService(_logger);
            if (!_folderJumpHotkeyService.TryRegisterHotkey("Ctrl+G", OnFolderJumpHotkey, out var jumpErr))
            {
                _logger.Warning("Ctrl+G folder jump hotkey failed: {Error}", jumpErr);
                _folderJumpHotkeyService.Dispose();
                _folderJumpHotkeyService = null;
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Apply folder jump hotkey failed");
        }
    }

    /// <summary>当前生效设置实例（首页模块开关等读取）</summary>
    private Settings? _currentSettings;

    /// <summary>文档预览开关（设置热更新缓存；默认开）</summary>
    private volatile bool _previewEnabled = true;

    /// <summary>DeepSeek 网络搜索快捷模式开关（设置热更新缓存；默认开）</summary>
    private volatile bool _deepSeekSearchEnabled = true;

    /// <summary>添加应用（可预填：拖拽/捕获流程）</summary>
    /// <summary>使用提示窗（2.1.0）：WebView2 内嵌官方演示网页。托盘"使用提示"/主面板 F1/启动自动弹共用。</summary>
    public void ShowDemoWindow()
    {
        try
        {
            var win = new DemoWindow(_currentSettings ?? new Settings(), _repository, _logger);
            win.Show();
            win.Activate();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Show demo window failed");
        }
    }

    private async void ShowAddApp(AppItem? prefill = null)
    {
        try
        {
            if (_repository == null) return;

            AddAppWindow addWindow;
            _mainWindow?.SuspendAutoHide();
            try
            {
                addWindow = new AddAppWindow(prefill);
                TrySetOwner(addWindow);

                if (addWindow.ShowDialog() != true || addWindow.Result == null)
                    return;
            }
            finally
            {
                _mainWindow?.ResumeAutoHide();
            }

            PinyinProvider.Instance.EnsurePinyin(addWindow.Result);
            await _repository.AddAsync(addWindow.Result);
            _mainWindow?.RefreshApps();
            _logger?.Information("Added app: {Name}", addWindow.Result.Name);
        }
        catch (Exception ex)
        {
            _logger?.Error(ex, "Add app failed");
        }
    }

    /// <summary>
    /// 运行中捕获：隐藏面板 → 捕获目标窗口进程 → 预填入库。
    /// 关键点：托盘菜单/任务栏右键弹出后"当前前台"已不是目标窗口（是菜单自己），
    /// 必须用前台窗口跟踪器记住的"菜单弹出前的窗口"作为第一候选。
    /// </summary>
    private async void CaptureCurrentWindow()
    {
        try
        {
            if (_logger == null) return;

            // 先隐藏面板，让被遮挡的目标窗口回到前台再捕获
            _mainWindow?.HidePalette();
            await Task.Delay(300);

            RawApp? raw = null;
            await Task.Run(() =>
            {
                var scanner = new ProcessScanner(_logger);

                // 候选顺序：跟踪器记住的最后有效前台窗口 → 实时前台窗口
                var tracked = _foregroundTracker?.LastForeground ?? IntPtr.Zero;
                if (tracked != IntPtr.Zero)
                {
                    raw = scanner.CaptureWindow(tracked);
                    if (raw != null && IsSelfProcess(raw)) raw = null;
                }

                if (raw == null)
                {
                    raw = scanner.CaptureForeground();
                    if (raw != null && IsSelfProcess(raw)) raw = null;
                }
            });

            if (raw == null)
            {
                MessageBox.Show(UiText.T("app.capture.none"), UiText.T("main.title.info"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var prefill = new AppItem
            {
                Name = raw.Name,
                Path = raw.Path,
                Args = raw.Args,
                WorkDir = raw.WorkDir,
                IconPath = raw.IconPath,
                Type = AppType.Exe,
                Source = AppSource.Process
            };

            ShowAddApp(prefill);
        }
        catch (Exception ex)
        {
            _logger?.Error(ex, "Capture foreground window failed");
        }
    }

    /// <summary>排除轻启自身（托盘/面板窗口被误捕获）</summary>
    private static bool IsSelfProcess(RawApp raw)
    {
        if (raw.Name.Contains("QuickPalette", StringComparison.OrdinalIgnoreCase))
            return true;

        try
        {
            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            return !string.IsNullOrEmpty(raw.Path) &&
                   raw.Path.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// &gt;import 命令 / 设置页"批量导入"：复用首次向导的扫描 + 勾选 + 导入
    /// （开始菜单 / 注册表 / UWP 全覆盖），导入完成后主面板立即刷新。
    /// </summary>
    private async void ShowImportWizard()
    {
        try
        {
            if (_repository == null || _logger == null)
                return;

            var settings = await _repository.GetAsync();
            _mainWindow?.SuspendAutoHide();
            try
            {
                var wizard = new FirstRunWindow(
                    _repository, new FilterService(settings), _logger, settings.Hotkey, importMode: true);
                wizard.ShowDialog();
            }
            finally
            {
                _mainWindow?.ResumeAutoHide();
            }

            _mainWindow?.RefreshApps();
        }
        catch (Exception ex)
        {
            _logger?.Error(ex, "Show import wizard failed");
        }
    }

    private async void ShowSettings()
    {
        try
        {
            if (_repository == null || _logger == null || _searchEngine == null)
                return;

            // 热键服务初始化失败过也不阻塞设置页：惰性补建，保证用户总能改热键
            if (_hotkeyService == null)
            {
                try
                {
                    _hotkeyService = new HotkeyService(_logger);
                }
                catch (Exception ex)
                {
                    _logger.Error(ex, "Lazy HotkeyService creation failed");
                    MessageBox.Show(
                        $"全局热键服务不可用：{ex.Message}",
                        UiText.T("app.hotkey.conflict.title"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }
            }

            _mainWindow?.SuspendAutoHide();
            try
            {
                var settingsWindow = new SettingsWindow(_repository, _logger, _hotkeyService, OnHotkeyPressed, _fileSearchManager,
                    () => _mainWindow?.RefreshApps(),
                    onUsbCheckRequested: ShowUsbAssistantNow,
                    onSettingsApplied: () => _ = ReloadAndApplyAsync());
                TrySetOwner(settingsWindow);

                settingsWindow.ShowDialog();
            }
            finally
            {
                _mainWindow?.ResumeAutoHide();
            }

            // 保存后重新加载设置并热更新（抽为 ReloadAndApplyAsync，供开关即时生效共用）
            await ReloadAndApplyAsync();
        }
        catch (Exception ex)
        {
            _logger?.Error(ex, "Show settings failed");
            try
            {
                MessageBox.Show(
                    string.Format(UiText.T("app.settings.failed"), ex.Message),
                    UiText.T("app.settings.failed.title"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            catch
            {
                // 提示失败不影响退出
            }
        }
    }

    /// <summary>重载设置并热更新模块（2.7.0：开关即时生效与保存按钮共用；
    /// 2.7.1 增量化：热键类副作用只在值变化时执行——拨一个开关不再重注册全部全局热键，
    /// 消除瞬时失效窗口。重置设置=全字段变化=自动全量应用，无需特例。</summary>
    private async Task ReloadAndApplyAsync()
    {
        var old = _currentSettings;
        var updated = await _repository.GetAsync();
        bool Changed(Func<Settings, object?> pick) =>
            old == null || !Equals(pick(old), pick(updated));

        _searchEngine.MaxResults = updated.MaxResults;
        UiText.SetLocale(updated.Locale);
        ApplyTheme(updated.Theme); // 内部同源判断，幂等
        _fileSearchManager?.Configure(updated.FileSearchEnabled);
        _previewEnabled = updated.PreviewEnabled;
        _deepSeekSearchEnabled = updated.DeepSeekSearchEnabled;
        _currentSettings = updated;
        _linkAssistant?.UpdateSettings(updated); // 剪贴板排除名单等热更新立即生效（不能等工具箱其他设置变化）

        if (Changed(s => s.FolderJumpEnabled))
        {
            ApplyFolderJumpHotkey(updated.FolderJumpEnabled);
        }

        if (Changed(s => s.ClipboardHotkey) || Changed(s => s.ClipboardHistoryEnabled))
        {
            ApplyClipboardHotkey(updated.ClipboardHotkey, updated.ClipboardHistoryEnabled);
        }

        if (Changed(s => s.DragDockEnabled))
        {
            ApplyDragDock(updated.DragDockEnabled);
        }

        if (Changed(s => s.ScreenshotHotkey))
        {
            UpdateScreenshotHotkey(updated.ScreenshotHotkey);
        }

        var clipExcludeChanged = old == null ||
                                 !(old.ClipboardExcludePrograms ?? new List<string>())
                                     .SequenceEqual(updated.ClipboardExcludePrograms ?? new List<string>(),
                                         StringComparer.OrdinalIgnoreCase);
        if (Changed(s => s.TopmostHotkey) || Changed(s => s.TopmostToolEnabled) || Changed(s => s.UsbAssistantEnabled) ||
            Changed(s => s.LinkAssistantEnabled) || Changed(s => s.LinkCatMeeting) || Changed(s => s.LinkCatRemote) ||
            Changed(s => s.LinkCatCloud) || Changed(s => s.LinkCatDownload) || Changed(s => s.LinkCatMedia) ||
            Changed(s => s.LinkCatWeb) || Changed(s => s.LinkCatOther) || Changed(s => s.LinkDedupMinutes) ||
            Changed(s => s.LinkSmartJump) || clipExcludeChanged)
        {
            UpdateToolboxServices(updated);
        }

        // 设置数据透传（轻量，总是执行）
        _screenshotService?.UpdateSettings(updated);
        _recordingService?.UpdateSettings(updated);

        // 重新加载应用列表
        _mainWindow?.RefreshApps();
    }

    /// <summary>设置页截图（--settings-shot 验证用）：WPF 树渲染 + 真屏合成双份
    /// ——RenderTargetBitmap 不含 DWM/accent 合成层，白漏必须用真屏对照才能看到（2.7.0）。</summary>
    /// <summary>合成一张英文报错界面用于截图翻译验收；不读取真实屏幕。</summary>
    private static BitmapSource CreateTranslationSampleImage()
    {
        const int width = 1200;
        const int height = 660;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var dark = new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x27));
            var body = new SolidColorBrush(Color.FromRgb(0x33, 0x41, 0x55));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF4, 0xF6, 0xFA)), null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x2A, 0x3A)), null, new Rect(0, 0, width, 80));
            dc.DrawText(new FormattedText("Update failed", CultureInfo.GetCultureInfo("en-US"),
                FlowDirection.LeftToRight, new Typeface("Segoe UI Semibold"), 30, Brushes.White, 1.0), new Point(40, 22));
            dc.DrawText(new FormattedText("Unable to connect to the update server", CultureInfo.GetCultureInfo("en-US"),
                FlowDirection.LeftToRight, new Typeface("Segoe UI Semibold"), 34, dark, 1.0), new Point(50, 110));
            dc.DrawText(new FormattedText("We could not reach the server. Please check your network connection and try again.",
                CultureInfo.GetCultureInfo("en-US"), FlowDirection.LeftToRight, new Typeface("Segoe UI"), 27, body, 1.0),
                new Point(50, 178));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xE8, 0xED, 0xF5)), null, new Rect(50, 250, 1100, 170));
            dc.DrawText(new FormattedText(
                "Error code: 0x80072EFD\nThe remote server did not respond in time. Your settings have not been changed.",
                CultureInfo.GetCultureInfo("en-US"), FlowDirection.LeftToRight, new Typeface("Segoe UI"), 25, body, 1.0),
                new Point(72, 280));
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)), null,
                new Rect(50, 480, 190, 64), 8, 8);
            dc.DrawText(new FormattedText("Retry", CultureInfo.GetCultureInfo("en-US"), FlowDirection.LeftToRight,
                new Typeface("Segoe UI Semibold"), 28, Brushes.White, 1.0), new Point(108, 493));
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0xDD, 0xE3, 0xEE)), null,
                new Rect(260, 480, 190, 64), 8, 8);
            dc.DrawText(new FormattedText("Cancel", CultureInfo.GetCultureInfo("en-US"), FlowDirection.LeftToRight,
                new Typeface("Segoe UI Semibold"), 28, dark, 1.0), new Point(310, 493));
            dc.DrawText(new FormattedText("Open folder", CultureInfo.GetCultureInfo("en-US"), FlowDirection.LeftToRight,
                new Typeface("Segoe UI Semibold"), 26, dark, 1.0), new Point(500, 495));
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static void CaptureSettingsPage(Window win, string fileName)
    {
        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
            Math.Max(1, (int)win.ActualWidth),
            Math.Max(1, (int)win.ActualHeight),
            96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        rtb.Render(win);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
        using (var fs = new System.IO.FileStream(
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), fileName), System.IO.FileMode.Create))
        {
            encoder.Save(fs);
        }

        // 真屏合成对照（CopyFromScreen 抓的是最终合成结果；全屏存盘，DPI 无关）
        try
        {
            var vs = System.Windows.Forms.SystemInformation.VirtualScreen;
            using var bmp = new System.Drawing.Bitmap(vs.Width, vs.Height);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(vs.X, vs.Y, 0, 0, bmp.Size);
            }

            bmp.Save(System.IO.Path.Combine(System.IO.Path.GetTempPath(), fileName.Replace(".png", "_live.png")));
        }
        catch
        {
        }
    }

    private static T? FindVisualDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T hit)
            {
                return hit;
            }

            var deep = FindVisualDescendant<T>(child);
            if (deep != null)
            {
                return deep;
            }
        }

        return null;
    }

    private static void CollectVisualDescendants<T>(DependencyObject root, List<T> found) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T hit)
            {
                found.Add(hit);
            }

            CollectVisualDescendants(child, found);
        }
    }

    /// <summary>&gt;theme 命令：切换并持久化主题</summary>
    private async void SwitchTheme(string theme)
    {
        try
        {
            if (_repository == null) return;

            var settings = await _repository.GetAsync();
            settings.Theme = theme;
            await _repository.SaveAsync(settings);
            ApplyTheme(theme);
            _mainWindow?.RequestHomeRefresh(); // 首页代码构建元素的主题色需重建
            _logger?.Information("Theme switched: {Theme}", theme);
        }
        catch (Exception ex)
        {
            _logger?.Error(ex, "Switch theme failed");
        }
    }

    /// <summary>&gt;backup 命令：立即备份 apps.json / settings.json 并做备份轮转</summary>
    private void BackupNow()
    {
        try
        {
            if (_repository == null) return;

            var dataDir = _repository.DataDirectory;
            var backupsDir = Path.Combine(dataDir, "backups");
            Directory.CreateDirectory(backupsDir);

            foreach (var name in new[] { "apps.json", "settings.json" })
            {
                var src = Path.Combine(dataDir, name);
                if (!File.Exists(src)) continue;

                var dst = Path.Combine(backupsDir,
                    $"{Path.GetFileNameWithoutExtension(name)}_{DateTime.UtcNow:yyyyMMdd_HHmmss}.json");
                File.Copy(src, dst, true);
            }

            _repository.CleanupOldBackups(10); // 备份轮转，防止 backups 无限增长

            MessageBox.Show(string.Format(UiText.T("app.backup.done"), backupsDir),
                UiText.T("main.title.info"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            _logger?.Error(ex, "Backup failed");
            MessageBox.Show(string.Format(UiText.T("app.backup.failed"), ex.Message),
                UiText.T("main.title.error"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>托盘"退出"：真正关闭主窗口（绕过 Closing 拦截）后退出</summary>
    /// <summary>
    /// 安全设置对话框 Owner：WPF 不允许把 Owner 设为"从未显示过"的窗口——
    /// 托盘直接打开设置/添加应用时主面板可能还没显示过，直接赋值会抛异常导致对话框根本打不开
    /// （表现为"先开一次主界面，设置才能打开"）。
    /// </summary>
    private void TrySetOwner(Window dialog)
    {
        try
        {
            if (_mainWindow != null && _mainWindow.IsLoaded)
            {
                dialog.Owner = _mainWindow;
            }
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "Set dialog owner failed (non-fatal, dialog opens without owner)");
        }
    }

    /// <summary>截图热键触发（Alt+D 或设置中的自定义键）</summary>
    private void OnScreenshotHotkeyPressed() => _screenshotService?.StartCapture();

    /// <summary>置顶窗口热键触发（Alt+F 或设置中的自定义键）</summary>
    private void OnTopmostHotkeyPressed()
    {
        if (_logger != null)
        {
            WindowTopmostTool.ToggleForeground(_logger);
        }
    }

    /// <summary>设置页修改置顶热键后重注册（失败保留旧热键并提示）</summary>
    private void UpdateTopmostHotkey(string hotkey)
    {
        try
        {
            _topmostHotkeyService ??= new HotkeyService(_logger!);
            if (!_topmostHotkeyService.TryRegisterHotkey(hotkey, OnTopmostHotkeyPressed, out var error))
            {
                _logger?.Warning("Topmost hotkey change failed: {Hotkey} ({Error})", hotkey, error);
                MessageBox.Show(
                    $"{string.Format(UiText.T("app.hotkey.conflict"), hotkey)}\n{error}",
                    UiText.T("app.hotkey.conflict.title"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            _logger?.Error(ex, "Topmost hotkey update failed");
        }
    }

    /// <summary>工具箱设置热更新：U盘小助手启停 + 置顶热键开关</summary>
    private void UpdateToolboxServices(Settings updated)
    {
        try
        {
            if (updated.UsbAssistantEnabled)
            {
                if (_usbMonitor == null)
                {
                    _usbMonitor = new UsbDriveMonitor(_logger!);
                    _usbMonitor.DriveArrived += drive => Dispatcher.BeginInvoke(() => ShowUsbPrompt(drive));
                    _usbMonitor.Start();
                    Exit += (_, _) => _usbMonitor?.Dispose();
                }
            }
            else
            {
                _usbMonitor?.Dispose();
                _usbMonitor = null;
            }

            if (updated.TopmostToolEnabled)
            {
                UpdateTopmostHotkey(updated.TopmostHotkey);
            }
            else
            {
                _topmostHotkeyService?.Dispose();
                _topmostHotkeyService = null;
                _folderJumpHotkeyService?.Dispose();
                _folderJumpHotkeyService = null;
            }

            // 链接助手开关与分类热更新
            if (updated.LinkAssistantEnabled)
            {
                _linkAssistant ??= new LinkAssistantService(_logger!);
                _linkAssistant.Start(updated);
                _linkAssistant.UpdateSettings(updated);
            }
            else
            {
                // 只停监听不销毁实例：保留 ContentRecorded 事件接线，重新启用时同一实例恢复即可。
                _linkAssistant?.Stop();
            }
        }
        catch (Exception ex)
        {
            _logger?.Error(ex, "Toolbox services update failed");
        }
    }

    /// <summary>U盘小助手：弹出提示窗（右下角通知位）</summary>
    private void ShowUsbPrompt(string drive)
    {
        try
        {
            var window = new UsbPromptWindow(_logger!, drive);
            window.Show();
            _logger?.Information("USB prompt shown: {Drive}", drive);
        }
        catch (Exception ex)
        {
            _logger?.Error(ex, "Show USB prompt failed");
        }
    }

    /// <summary>U盘小助手：手动打开（托盘菜单 / 设置·工具箱"立即检测"）——对当前插入的每个盘弹卡</summary>
    private void ShowUsbAssistantNow()
    {
        var drives = UsbDriveMonitor.GetRemovableDrives();
        if (drives.Count == 0)
        {
            _trayService?.ShowInfo(UiText.T("tray.usb"), "未检测到可移动磁盘");
            return;
        }

        foreach (var drive in drives)
        {
            ShowUsbPrompt(drive);
        }
    }

    /// <summary>设置页修改截图热键后重注册（失败保留旧热键并提示）</summary>
    private void UpdateScreenshotHotkey(string hotkey)
    {
        try
        {
            _screenshotHotkeyService ??= new HotkeyService(_logger!);
            if (!_screenshotHotkeyService.TryRegisterHotkey(hotkey, OnScreenshotHotkeyPressed, out var error))
            {
                _logger?.Warning("Screenshot hotkey change failed: {Hotkey} ({Error})", hotkey, error);
                MessageBox.Show(
                    $"{string.Format(UiText.T("app.hotkey.conflict"), hotkey)}\n{error}",
                    UiText.T("app.hotkey.conflict.title"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            _logger?.Error(ex, "Screenshot hotkey update failed");
        }
    }

    private void ExitApplication()
    {
        try
        {
            _radialWheel?.Dispose();
            _radialWheel = null;
            _mainWindow?.ForceClose();
            Shutdown();
        }
        catch (Exception ex)
        {
            _logger?.Error(ex, "Exit failed");
        }
    }

    /// <summary>拼音补全：启动加载白名单后对所有项补一次（只填空值）</summary>
    private async Task EnsurePinyinAsync(List<AppItem> apps, bool degraded)
    {
        try
        {
            var changed = false;
            foreach (var app in apps)
            {
                if (string.IsNullOrEmpty(app.Pinyin) || string.IsNullOrEmpty(app.PinyinInitials))
                {
                    PinyinProvider.Instance.EnsurePinyin(app);
                    changed = true;
                }
            }

            // 存量数据一次性补齐后落盘（降级模式不动用户文件）
            if (changed && !degraded && _repository != null)
            {
                await _repository.SaveAllAsync(apps);
            }
        }
        catch (Exception ex)
        {
            _logger?.Warning(ex, "Fill pinyin failed");
        }
    }

    /// <summary>
    /// 应用主题（dark/light/system；system 按系统实际生效主题选择字典）
    /// </summary>
    private void ApplyTheme(string theme)
    {
        try
        {
            if (System.Windows.Application.Current.Resources.MergedDictionaries.Count == 0) return;
            var themeDict = System.Windows.Application.Current.Resources.MergedDictionaries[0];

            var resolved = ThemeResolver.Resolve(theme);
            var source = resolved == "light" ? "Themes/LightTheme.xaml" : "Themes/DarkTheme.xaml";

            if (themeDict.Source == null ||
                !themeDict.Source.ToString().EndsWith(source, StringComparison.OrdinalIgnoreCase))
            {
                themeDict.Source = new Uri(source, UriKind.Relative);
                _logger?.Information("Theme applied: {Theme} -> {Resolved}", theme, resolved);
            }

            // Win10 纯色版（产品规则）：BgGlass 覆盖为 BgWindow 实色——无磨砂、纯色界面
            if (Environment.OSVersion.Version.Build < 22000 &&
                System.Windows.Application.Current.Resources["BgWindow"] is System.Windows.Media.Brush bg)
            {
                var color = (bg as System.Windows.Media.SolidColorBrush)?.Color ?? System.Windows.Media.Color.FromRgb(0x2B, 0x34, 0x46);
                System.Windows.Application.Current.Resources["BgGlass"] = new System.Windows.Media.SolidColorBrush(color);
            }

            // 主题切换后重刷 accent tint（2.7.0）：tint 按 BgWindow 亮度取色，
            // 换主题不重刷会留下旧主题的白纱/黑纱（设置窗'一块黑一块白'的根源之一）
            foreach (Window w in Current.Windows)
            {
                if (Services.Backdrop.GetIsEnabled(w))
                {
                    Services.Backdrop.Apply(w);
                }
            }

            // 同步窗口与托盘图标到对应主题版本（theme=system 时按实际生效主题选图标）
            _mainWindow?.ApplyIconTheme(theme);
            _trayService?.SetTheme(theme);
        }
        catch (Exception ex)
        {
            _logger?.Error(ex, "Failed to apply theme: {Theme}", theme);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _logger?.Information("=== 轻启退出 ===");

        _fileSearchManager?.Dispose();
        _hotkeyService?.Dispose();
        _screenshotHotkeyService?.Dispose();
        _screenshotService?.Dispose();
        _foregroundTracker?.Dispose();
        _trayService?.Dispose();
        _instanceLock?.Dispose();

        // 退出时关闭并落盘日志，避免最后几行丢失
        Log.CloseAndFlush();

        base.OnExit(e);
    }
}
