namespace QuickPalette.App;

using System.Diagnostics;
using System.Reflection;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using QuickPalette.AI.Providers;
using QuickPalette.App.Services;
using QuickPalette.Domain.Models;
using QuickPalette.Domain.Services;
using QuickPalette.Infrastructure.Security;
using QuickPalette.Infrastructure.Storage;
using Serilog;

/// <summary>
/// 设置窗口：
/// - 主题单选按 _settings.Theme 回显，切换即时预览；
/// - 热键由 HotkeyRecorderControl 录制（Alt 组合 / Oem / NumPad 正确处理、即时冲突探测），
///   保存时统一注册 _settings.Hotkey 并持久化，取消/关闭时若注册已改动则恢复原注册；
/// - MaxResults / 过滤规则（关键词、路径、白名单）/ 过滤系统组件开关均可编辑；
/// - 备份区：导出 / 导入 / 立即备份 / 从最近备份恢复 / 打开数据目录。
/// </summary>
public partial class SettingsWindow : Window
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "QuickPalette";

    private Services.GlassShadowWindow? _glassShadow;
    private readonly JsonRepository _repository;
    private readonly ILogger _logger;
    private readonly HotkeyService _hotkeyService;
    private readonly Action _onHotkeyPressed;

    /// <summary>批量导入完成后回调（刷新主面板应用池）</summary>
    private readonly Action? _onAppsImported;

    /// <summary>U盘小助手"立即检测"回调（工具箱页按钮）</summary>
    private readonly Action? _onUsbCheckRequested;
    private readonly Action? _onSettingsApplied;
    private readonly FileSearchManager? _fileSearchManager;
    private readonly DispatcherTimer _fileStatusTimer;

    private Settings _settings = new();
    private List<AppItem> _allApps = new();
    private List<AppItem> _filteredApps = new();
    private readonly DpapiSecretStore _aiSecrets;
    private bool _aiTestRunning;
    private List<AiCustomPrompt> _aiCustomPromptsDraft = new();
    private string? _editingAiCustomPromptId;

    /// <summary>窗口构造时的原热键快照（取消/关闭时恢复原注册用）</summary>
    private string _originalHotkey = string.Empty;

    /// <summary>窗口构造时的原主题快照（取消/关闭时恢复预览用）</summary>
    private string _originalTheme = "system";

    /// <summary>本次会话中注册是否已改动（未持久化前关闭需回滚）</summary>
    private bool _registrationChanged;

    /// <summary>是否已成功保存（保存后关闭不再回滚主题/热键）</summary>
    private bool _saved;

    /// <summary>控件回显期间抑制事件副作用</summary>
    private bool _loading;

    private BackupService? _backupService;

    public SettingsWindow(JsonRepository repository, ILogger logger, HotkeyService hotkeyService,
        Action onHotkeyPressed, FileSearchManager? fileSearchManager = null, Action? onAppsImported = null,
        Action? onUsbCheckRequested = null,
        Action? onSettingsApplied = null)
    {
        InitializeComponent();

                System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
        {
            CornerRadius = new CornerRadius(0),
            GlassFrameThickness = new Thickness(-1),
            ResizeBorderThickness = new Thickness(8), // 2.7.1：真可缩放（原 0=声明了 CanResize 却拖不动）
            CaptionHeight = 0,
        });
// Pane 影子窗（Win11）
        if (Environment.OSVersion.Version.Build >= 22000) // 隔离实验：临时禁用影子窗
        {
            _glassShadow = new Services.GlassShadowWindow(this);
            _glassShadow.Show();
        }

        // 关于页版本号跟随程序集版本（打包时由 publish.ps1 注入；不再写死版本）
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        AboutVersionText.Text = version == null || version.Major == 0
            ? "版本 未知"
            : $"版本 {version.Major}.{version.Minor}.{version.Build}";

        _repository = repository;
        _logger = logger;
        _aiSecrets = new DpapiSecretStore(repository.DataDirectory);
        _hotkeyService = hotkeyService;
        _onHotkeyPressed = onHotkeyPressed;
        _onAppsImported = onAppsImported;
        _onUsbCheckRequested = onUsbCheckRequested;
        _onSettingsApplied = onSettingsApplied;
        _fileSearchManager = fileSearchManager;

        // 定期刷新文件搜索状态（索引构建期间可见进度）
        _fileStatusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _fileStatusTimer.Tick += (s, e) => UpdateFileSearchStatus();
        _fileStatusTimer.Start();

        // 热键录制完成 → 只更新待保存的设置对象，不立即注册
        HotkeyRecorder.HotkeyChanged += (s, hotkey) =>
        {
            _settings.Hotkey = hotkey;
            _logger.Information("Hotkey recorded: {Hotkey}", hotkey);
        };

        // 截图热键录制（与主热键同一控件/交互；默认值 Alt+D）
        ScreenshotHotkeyRecorder.SetDefaultHotkey(new Settings().ScreenshotHotkey);
        ScreenshotHotkeyRecorder.HotkeyChanged += (s, hotkey) =>
        {
            _settings.ScreenshotHotkey = hotkey;
            _logger.Information("Screenshot hotkey recorded: {Hotkey}", hotkey);
        };

        // 置顶窗口热键录制（工具箱；默认值 Alt+F）
        TopmostHotkeyRecorder.SetDefaultHotkey(new Settings().TopmostHotkey);
        // 2.7.0 V3：剪贴板热键此前漏调 SetDefaultHotkey——"恢复默认"标签回落成主热键 Alt+S
        ClipboardHotkeyRecorder.SetDefaultHotkey(new Settings().ClipboardHotkey);
        TopmostHotkeyRecorder.HotkeyChanged += (s, hotkey) =>
        {
            _settings.TopmostHotkey = hotkey;
            _logger.Information("Topmost hotkey recorded: {Hotkey}", hotkey);
        };

        // 双栏导航：默认选中第一项（与 TabControl 页序一一对应）
        NavList.SelectedIndex = 0;

        // 导航矢量图标（svg/set；着色跟随导航项前景色，选中/悬停自动变色）
        NavAppsIcon.Content = QuickPalette.App.Screenshot.ToolbarIcons.Create("nav-apps", 17);
        NavHotkeyIcon.Content = QuickPalette.App.Screenshot.ToolbarIcons.Create("nav-hotkey", 17);
        NavScreenshotIcon.Content = QuickPalette.App.Screenshot.ToolbarIcons.Create("nav-screenshot", 17);
        NavToolboxIcon.Content = QuickPalette.App.Screenshot.ToolbarIcons.Create("nav-toolbox", 17);
        NavAiIcon.Content = QuickPalette.App.Screenshot.ToolbarIcons.Create("nav-ai", 17);
        NavGeneralIcon.Content = QuickPalette.App.Screenshot.ToolbarIcons.Create("nav-general", 17);
        NavFiltersIcon.Content = QuickPalette.App.Screenshot.ToolbarIcons.Create("nav-filters", 17);
        NavBackupIcon.Content = QuickPalette.App.Screenshot.ToolbarIcons.Create("nav-backup", 17);
        NavAboutIcon.Content = QuickPalette.App.Screenshot.ToolbarIcons.Create("nav-about", 17);

        // 窗口关闭：停表（修 DispatcherTimer 泄漏）+ 回滚未保存的注册/主题
        Closed += (s, e) => OnWindowClosed();

        Loaded += async (s, e) => await LoadDataAsync();
    }

    #region 加载 / 回显

    private async Task LoadDataAsync()
    {
        try
        {
            // 加载设置
            _settings = await _repository.GetAsync();

            _originalHotkey = _settings.Hotkey;
            _originalTheme = _settings.Theme;

            UiText.SetLocale(_settings.Locale);
            ApplyUiText();
            ApplySettingsToUI();

            // 加载应用列表
            _allApps = await _repository.GetAllAsync();
            _filteredApps = new List<AppItem>(_allApps);
            AppsDataGrid.ItemsSource = _filteredApps;
            StatusText.Text = UiText.Format("Settings.StatusTotal", _allApps.Count);

            UpdateFileSearchStatus();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to load settings");
            MessageBox.Show(UiText.T("Settings.LoadFailed"),
                UiText.T("Common.Error"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>
    /// 界面文案本地化（按钮 / 标题）
    /// </summary>
    private void ApplyUiText()
    {
        Title = UiText.T("Settings.Title");
        TitleText.Text = StripEmoji(UiText.T("Settings.WindowTitle")); // 图标由 svg 提供，去 emoji

        TabAppsItem.Header = UiText.T("Settings.TabApps");
        TabHotkeyItem.Header = UiText.T("Settings.TabHotkey");
        TabScreenshotItem.Header = UiText.T("Settings.TabScreenshot");
        TabAiItem.Header = UiText.T("Settings.TabAi");
        TabGeneralItem.Header = UiText.T("Settings.TabGeneral");
        TabFiltersItem.Header = UiText.T("Settings.TabFilters");
        TabBackupItem.Header = UiText.T("Settings.TabBackup");

        // 左侧导航标签（与页签同源文案；图标由 svg/set 提供，去除文案自带的 emoji）
        NavAppsText.Text = StripEmoji(UiText.T("Settings.TabApps"));
        NavHotkeyText.Text = StripEmoji(UiText.T("Settings.TabHotkey"));
        NavScreenshotText.Text = StripEmoji(UiText.T("Settings.TabScreenshot"));
        NavToolboxText.Text = StripEmoji(UiText.T("Settings.TabToolbox"));
        NavAiText.Text = StripEmoji(UiText.T("Settings.TabAi"));
        NavGeneralText.Text = StripEmoji(UiText.T("Settings.TabGeneral"));
        NavFiltersText.Text = StripEmoji(UiText.T("Settings.TabFilters"));
        NavBackupText.Text = StripEmoji(UiText.T("Settings.TabBackup"));
        NavAboutText.Text = StripEmoji(UiText.T("Settings.TabAbout"));

        AddAppButton.Content = UiText.T("Settings.AddApp");
        ImportAppsButton.Content = UiText.T("Settings.ImportApps");
        CancelButton.Content = UiText.T("Common.Close"); // 2.7.1 §2.6：取消→关闭（开关即时生效后'取消'名不副实）
        SaveButton.Content = UiText.T("Common.Save");

        HotkeySectionTitle.Text = UiText.T("Settings.HotkeySection");
        HotkeyUsageTitle.Text = UiText.T("Settings.HotkeyUsage");
        HotkeyTriggerHint.Text = UiText.T("Settings.HotkeyTrigger");

        GeneralTitle.Text = UiText.T("Settings.GeneralSection");
        AppearanceTitle.Text = UiText.T("Settings.Appearance");
        ThemeLight.Content = UiText.T("Settings.ThemeLight");
        ThemeDark.Content = UiText.T("Settings.ThemeDark");
        ThemeSystem.Content = UiText.T("Settings.ThemeSystem");
        ThemeHintText.Text = UiText.T("Settings.ThemePreviewHint");
        StartupTitle.Text = UiText.T("Settings.Startup");
        AutoStartCheckBox.Content = UiText.T("Settings.AutoStart");
        MaxResultsTitle.Text = UiText.T("Settings.MaxResultsLabel");
        PreviewTitle.Text = UiText.T("Settings.PreviewSection");
        PreviewDesc.Text = UiText.T("Settings.PreviewDesc");
        PreviewCheckBox.Content = UiText.T("Settings.PreviewEnable");
        DeepSeekTitle.Text = UiText.T("Settings.DeepSeekSection");
        DeepSeekDesc.Text = UiText.T("Settings.DeepSeekDesc");
        DeepSeekCheckBox.Content = UiText.T("Settings.DeepSeekEnable");
        DeepSeekHint.Text = UiText.T("Settings.DeepSeekHint");
        FileSearchTitle.Text = UiText.T("Settings.FileSearchSection");
        FileSearchDesc.Text = UiText.T("Settings.FileSearchDesc");
        FileSearchCheckBox.Content = UiText.T("Settings.FileSearchEnable");
        RebuildIndexButton.Content = UiText.T("Settings.RebuildIndex");
        ResetTitle.Text = UiText.T("Settings.ResetSection");
        ResetDesc.Text = UiText.T("Settings.ResetDesc");
        ResetButton.Content = UiText.T("Settings.ResetButton");

        // 截图
        ScreenshotSectionTitle.Text = UiText.T("Settings.ScreenshotSection");
        ScreenshotHotkeyTitle.Text = UiText.T("Settings.ScreenshotHotkey");
        ScreenshotHotkeyHint.Text = UiText.T("Settings.ScreenshotHotkeyHint");
        ScreenshotSmartCheckBox.Content = UiText.T("Settings.ScreenshotSmartSelect");
        ScreenshotDefaultToolTitle.Text = UiText.T("Settings.ScreenshotDefaultTool");
        ScreenshotColorFormatTitle.Text = UiText.T("Settings.ScreenshotColorFormat");
        ScreenshotMosaicTitle.Text = UiText.T("Settings.ScreenshotMosaicGranularity");
        ScreenshotSaveDirTitle.Text = UiText.T("Settings.ScreenshotSaveDir");
        ScreenshotSaveDirHint.Text = UiText.T("Settings.ScreenshotSaveDirHint");
        ScreenshotBrowseButton.Content = UiText.T("Settings.ScreenshotBrowse");
        ScreenshotTemplateTitle.Text = UiText.T("Settings.ScreenshotFileNameTemplate");
        ScreenshotTemplateHint.Text = UiText.T("Settings.ScreenshotFileNameTemplateHint");
        FillScreenshotCombos();

        FiltersTitle.Text = UiText.T("Settings.FiltersSection");
        FiltersDesc.Text = UiText.T("Settings.FiltersDesc");
        FilterSystemComponentsCheckBox.Content = UiText.T("Settings.FilterSystemComponents");
        FilterKeywordsTitle.Text = UiText.T("Settings.FilterKeywords");
        FilterPathsTitle.Text = UiText.T("Settings.FilterPaths");
        WhitelistTitle.Text = UiText.T("Settings.Whitelist");
        KeywordsAddButton.Content = UiText.T("Common.Add");
        KeywordsRemoveButton.Content = UiText.T("Common.Delete");
        PathsAddButton.Content = UiText.T("Common.Add");
        PathsRemoveButton.Content = UiText.T("Common.Delete");
        WhitelistAddButton.Content = UiText.T("Common.Add");
        WhitelistRemoveButton.Content = UiText.T("Common.Delete");

        BackupTitle.Text = UiText.T("Settings.BackupSection");
        BackupDesc.Text = UiText.T("Settings.BackupDesc");
        BackupNowButton.Content = UiText.T("Settings.BackupNow");
        ExportBackupButton.Content = UiText.T("Settings.ExportBackup");
        ImportBackupButton.Content = UiText.T("Settings.ImportBackup");
        RestoreLatestButton.Content = UiText.T("Settings.RestoreLatest");
        OpenDataDirButton.Content = UiText.T("Settings.OpenDataDir");
    }

    /// <summary>
    /// 所有控件按 _settings 回显（含主题单选，修"保存即覆盖成 dark"）
    /// </summary>
    /// <summary>左侧导航 → 切换右侧页内容（索引一一对应）</summary>
    private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NavList.SelectedIndex >= 0)
        {
            MainTabs.SelectedIndex = NavList.SelectedIndex;
        }
    }

    /// <summary>标题栏拖动移动窗口（无边框自绘窗口的标准做法）</summary>
    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // 鼠标键已释放等竞态，忽略
        }
    }

    /// <summary>去掉文案开头的 emoji/符号前缀（图标改由 svg 提供）</summary>
    private static string StripEmoji(string text)
        => System.Text.RegularExpressions.Regex.Replace(text ?? string.Empty, "^[^a-zA-Z\u4e00-\u9fff]+", "");

    private void ApplySettingsToUI()
    {
        _loading = true;
        try
        {
            // 热键
            HotkeyRecorder.Hotkey = _settings.Hotkey;
            HotkeyRecorder.RegisteredHotkey = _originalHotkey;

            // 截图
            ScreenshotHotkeyRecorder.Hotkey = _settings.ScreenshotHotkey;
            ScreenshotHotkeyRecorder.RegisteredHotkey = _settings.ScreenshotHotkey;
            ScreenshotSmartCheckBox.IsChecked = _settings.ScreenshotSmartSelect;
            ScreenshotSaveDirBox.Text = _settings.ScreenshotSaveDir;
            ScreenshotTemplateBox.Text = _settings.ScreenshotFileNameTemplate;
            ScreenshotMosaicSlider.Value = Math.Clamp(_settings.ScreenshotMosaicGranularity, 4, 48);
            FillScreenshotCombos();

            // 工具箱：置顶窗口 / U盘小助手
            TopmostToolCheckBox.IsChecked = _settings.TopmostToolEnabled;
            TopmostHotkeyRecorder.Hotkey = _settings.TopmostHotkey;
            TopmostHotkeyRecorder.RegisteredHotkey = _settings.TopmostHotkey;
            UsbAssistantCheckBox.IsChecked = _settings.UsbAssistantEnabled;

            // 小助手：链接助手
            LinkAssistantCheckBox.IsChecked = _settings.LinkAssistantEnabled;
            LinkCatMeetingCheckBox.IsChecked = _settings.LinkCatMeeting;
            LinkCatRemoteCheckBox.IsChecked = _settings.LinkCatRemote;
            LinkCatCloudCheckBox.IsChecked = _settings.LinkCatCloud;
            LinkCatDownloadCheckBox.IsChecked = _settings.LinkCatDownload;
            LinkCatMediaCheckBox.IsChecked = _settings.LinkCatMedia;
            LinkCatWebCheckBox.IsChecked = _settings.LinkCatWeb;
            LinkCatOtherCheckBox.IsChecked = _settings.LinkCatOther;
            foreach (ComboBoxItem item in LinkDedupBox.Items)
            {
                if ((item.Tag as string) == _settings.LinkDedupMinutes.ToString())
                {
                    LinkDedupBox.SelectedItem = item;
                    break;
                }
            }

            if (LinkDedupBox.SelectedItem == null)
            {
                LinkDedupBox.SelectedIndex = 1;
            }

            LinkSmartJumpCheckBox.IsChecked = _settings.LinkSmartJump;

            // 录屏
            foreach (ComboBoxItem item in RecordFpsBox.Items)
            {
                if ((item.Tag as string) == _settings.RecordFps.ToString())
                {
                    RecordFpsBox.SelectedItem = item;
                    break;
                }
            }

            if (RecordFpsBox.SelectedItem == null)
            {
                RecordFpsBox.SelectedIndex = 2;
            }

            RecordMicCheckBox.IsChecked = _settings.RecordMicEnabled;
            RecordSystemAudioCheckBox.IsChecked = _settings.RecordSystemAudioEnabled;
            RecordSaveDirBox.Text = string.IsNullOrWhiteSpace(_settings.RecordSaveDir)
                ? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "轻启录制")
                : _settings.RecordSaveDir;
            RecordTemplateBox.Text = _settings.RecordFileNameTemplate;

            // 主题单选回显
            var theme = _settings.Theme?.Trim().ToLowerInvariant();
            ThemeLight.IsChecked = theme == "light";
            ThemeDark.IsChecked = theme == "dark";
            ThemeSystem.IsChecked = theme is not ("light" or "dark");

            // 结果条数
            MaxResultsSlider.Value = Math.Clamp(_settings.MaxResults, 5, 20);
            MaxResultsHint.Text = UiText.Format("Settings.MaxResultsHint", (int)MaxResultsSlider.Value);

            // 启动 / 文档预览 / DeepSeek 搜索 / 文件搜索 / 过滤开关
            AutoStartCheckBox.IsChecked = IsAutoStartEnabled();
            ShowDemoOnStartupCheckBox.IsChecked = _settings.ShowDemoOnStartup;

            // 中键轮盘（2.4.0）
            WheelEnabledCheckBox.IsChecked = _settings.WheelEnabled;
            WheelSensitivitySlider.Value = Math.Clamp(_settings.WheelSensitivity, 6, 40);
            WheelSlotABox.Text = _settings.WheelCustomSlotA ?? string.Empty;
            WheelSlotBBox.Text = _settings.WheelCustomSlotB ?? string.Empty;
            WheelBlacklistList.ItemsSource = _settings.WheelBlacklist;

            // 内置扇区停用（2.5.0）：勾选=保留
            WheelItemSearch.IsChecked = !_settings.WheelDisabledBuiltins.Contains("search");
            WheelItemShelf.IsChecked = !_settings.WheelDisabledBuiltins.Contains("shelf");
            WheelItemShot.IsChecked = !_settings.WheelDisabledBuiltins.Contains("shot");
            WheelItemRecord.IsChecked = !_settings.WheelDisabledBuiltins.Contains("record");
            WheelItemSettings.IsChecked = !_settings.WheelDisabledBuiltins.Contains("settings");
            WheelItemHome.IsChecked = !_settings.WheelDisabledBuiltins.Contains("home");
            foreach (ComboBoxItem item in WheelTriggerCombo.Items)
            {
                if (string.Equals((string?)item.Tag, _settings.WheelTriggerButton, StringComparison.OrdinalIgnoreCase))
                {
                    WheelTriggerCombo.SelectedItem = item;
                    break;
                }
            }
            PreviewCheckBox.IsChecked = _settings.PreviewEnabled;
            DeepSeekCheckBox.IsChecked = _settings.DeepSeekSearchEnabled;

            // AI 助手（2.8.0 第一阶段：DeepSeek；API Key 单独走 DPAPI，不回显明文）
            AiEnabledCheckBox.IsChecked = _settings.AiEnabled;
            AiApiUrlBox.Text = string.IsNullOrWhiteSpace(_settings.AiApiBaseUrl)
                ? DeepSeekChatClient.DefaultBaseUrl
                : _settings.AiApiBaseUrl.Trim();
            AiModelNameBox.Text = string.IsNullOrWhiteSpace(_settings.AiModel)
                ? DeepSeekChatClient.DefaultModel
                : _settings.AiModel.Trim();
            AiApiKeyBox.Password = string.Empty;
            AiTestStatusText.Text = string.Empty;
            AiVisionEnabledCheckBox.IsChecked = _settings.AiVisionEnabled;
            RefreshAiStatus();
            RefreshAiVisionStatus();
            _aiCustomPromptsDraft = AiCustomPromptSanitizer.Normalize(_settings.AiCustomPrompts);
            _editingAiCustomPromptId = null;
            AiCustomPromptNameBox.Text = string.Empty;
            AiCustomPromptTextBox.Text = string.Empty;
            AiCustomPromptStatusText.Text = string.Empty;
            AiCustomPromptSaveButton.Content = "添加选项";
            AiCustomPromptCancelEditButton.Visibility = Visibility.Collapsed;
            RefreshAiCustomPromptList();

            FileSearchCheckBox.IsChecked = _settings.FileSearchEnabled;
            FilterSystemComponentsCheckBox.IsChecked = _settings.FilterSystemComponents;

            // 启动器首页模块开关
            HomePinnedCheckBox.IsChecked = _settings.HomeShowPinned;
            HomeRecentFilesCheckBox.IsChecked = _settings.HomeShowRecentFiles;
            HomeQuickActionsCheckBox.IsChecked = _settings.HomeShowQuickActions;
            HomeFolderJumpCheckBox.IsChecked = _settings.FolderJumpEnabled;
            HomeTodoCheckBox.IsChecked = _settings.HomeShowTodo;
            HomeCountdownCheckBox.IsChecked = _settings.HomeShowCountdown;
            HomeClipboardCheckBox.IsChecked = _settings.HomeShowClipboard;
            HomeRecentShotsCheckBox.IsChecked = _settings.HomeShowRecentShots;
            HomeFoldersCheckBox.IsChecked = _settings.HomeShowFolders;
            AttachmentCheckBox.IsChecked = _settings.AttachmentEnabled;
            QueryActionsCheckBox.IsChecked = _settings.QueryActionsEnabled;
            HomeMappedFolderCheckBox.IsChecked = _settings.HomeShowMappedFolder;
            MappedFolderBox.Text = _settings.HomeMappedFolder;
            RefreshFoldersEditor();
            RefreshCountdownEditor();

            // 超级中转窗
            ClipboardHistoryCheckBox.IsChecked = _settings.ClipboardHistoryEnabled;
            ClipboardHotkeyRecorder.Hotkey = _settings.ClipboardHotkey;
            DragDockCheckBox.IsChecked = _settings.DragDockEnabled;
            RefreshExcludeEditor();
            foreach (ComboBoxItem item in AttachmentWindowBox.Items)
            {
                if (int.TryParse(item.Tag as string, out var sec) && sec == _settings.AttachmentWindowSeconds)
                {
                    AttachmentWindowBox.SelectedItem = item;
                    break;
                }
            }

            if (AttachmentWindowBox.SelectedItem == null)
            {
                AttachmentWindowBox.SelectedIndex = 1;
            }

            // 过滤规则列表
            RefreshFilterLists();
        }
        finally
        {
            _loading = false;
        }
    }

    private void RefreshFilterLists()
    {
        KeywordsList.ItemsSource = null;
        KeywordsList.ItemsSource = _settings.FilterKeywords;
        PathsList.ItemsSource = null;
        PathsList.ItemsSource = _settings.FilterPaths;
        WhitelistItems.ItemsSource = null;
        WhitelistItems.ItemsSource = _settings.Whitelist;
    }

    #region 首页：常用文件夹 / 文件夹映射

    /// <summary>刷新「常用文件夹」编辑器列表</summary>
    private void RefreshFoldersEditor()
    {
        try
        {
            FoldersEditorHost.Children.Clear();
            var store = new QuickPalette.Infrastructure.Storage.FoldersStore(_repository.DataDirectory, _logger);
            foreach (var folder in store.GetFolders())
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
                row.Children.Add(new TextBlock
                {
                    Text = folder,
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    MaxWidth = 380,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    ToolTip = folder,
                });
                var del = new Button
                {
                    Content = "移除",
                    Width = 52,
                    Height = 22,
                    Margin = new Thickness(10, 0, 0, 0),
                    Cursor = Cursors.Hand,
                };
                var targetFolder = folder;
                del.Click += (_, _) =>
                {
                    store.Remove(targetFolder);
                    store.Save();
                    RefreshFoldersEditor();
                };
                row.Children.Add(del);
                FoldersEditorHost.Children.Add(row);
            }

            if (FoldersEditorHost.Children.Count == 0)
            {
                FoldersEditorHost.Children.Add(new TextBlock
                {
                    Text = "（暂无，点击下方添加）",
                    FontSize = 11,
                    Foreground = (Brush)FindResource("TextDim2"),
                });
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Refresh folders editor failed");
        }
    }

    private void FoldersAdd_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "选择常用文件夹" };
        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            var store = new QuickPalette.Infrastructure.Storage.FoldersStore(_repository.DataDirectory, _logger);
            store.Add(dialog.FolderName);
            store.Save();
            RefreshFoldersEditor();
        }
    }

    private void MappedFolderPick_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "选择要映射的文件夹" };
        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            MappedFolderBox.Text = dialog.FolderName;
        }
    }

    private void MappedFolderClear_Click(object sender, RoutedEventArgs e)
    {
        MappedFolderBox.Text = string.Empty;
    }

    /// <summary>刷新「不记录的程序」编辑器</summary>
    private void RefreshExcludeEditor()
    {
        try
        {
            ExcludeEditorHost.Children.Clear();
            foreach (var prog in _settings.ClipboardExcludePrograms.ToList())
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
                row.Children.Add(new TextBlock
                {
                    Text = prog,
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    MaxWidth = 320,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
                var del = new Button
                {
                    Content = "移除",
                    Width = 52,
                    Height = 22,
                    Margin = new Thickness(10, 0, 0, 0),
                    Cursor = Cursors.Hand,
                };
                var target = prog;
                del.Click += (_, _) =>
                {
                    _settings.ClipboardExcludePrograms.Remove(target);
                    RefreshExcludeEditor();
                };
                row.Children.Add(del);
                ExcludeEditorHost.Children.Add(row);
            }

            if (ExcludeEditorHost.Children.Count == 0)
            {
                ExcludeEditorHost.Children.Add(new TextBlock
                {
                    Text = "（暂无，点击下方添加）",
                    FontSize = 11,
                    Foreground = (Brush)FindResource("TextDim2"),
                });
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Refresh exclude editor failed");
        }
    }

    /// <summary>添加排除程序：从运行进程选择 或 浏览 exe 文件</summary>
    private void ExcludeAdd_Click(object sender, RoutedEventArgs e)
    {
        var win = new Window
        {
            Title = "添加排除程序",
            Width = 380,
            Height = 220,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            WindowStyle = WindowStyle.ToolWindow,
            ResizeMode = ResizeMode.NoResize,
            Background = (Brush)FindResource("BgWindow"),
        };

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock
        {
            Text = "正在运行的程序",
            FontSize = 12,
            Foreground = (Brush)FindResource("TextDim2"),
            Margin = new Thickness(0, 0, 0, 6),
        });

        // 运行进程下拉（进程名.exe 去重排序）
        var combo = new ComboBox { Height = 30, FontSize = 12 };
        try
        {
            var names = System.Diagnostics.Process.GetProcesses()
                .Select(p =>
                {
                    try
                    {
                        return p.ProcessName + ".exe";
                    }
                    catch
                    {
                        return null;
                    }
                })
                .Where(n => n != null)
                .Select(n => n!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var n in names)
            {
                combo.Items.Add(n);
            }

            if (combo.Items.Count > 0)
            {
                combo.SelectedIndex = 0;
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "List processes failed");
        }

        panel.Children.Add(combo);

        var browse = new Button
        {
            Content = "浏览 exe 文件…",
            Width = 130,
            Height = 26,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 10, 0, 0),
            Cursor = Cursors.Hand,
        };
        browse.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择要排除的程序",
                Filter = "程序 (*.exe)|*.exe",
            };
            if (dlg.ShowDialog() == true)
            {
                combo.Items.Add(System.IO.Path.GetFileName(dlg.FileName));
                combo.SelectedIndex = combo.Items.Count - 1;
            }
        };
        panel.Children.Add(browse);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var ok = new Button { Content = "添加", Width = 72, Height = 28, Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand };
        var cancel = new Button { Content = "取消", Width = 72, Height = 28, Cursor = Cursors.Hand };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        win.Content = panel;

        ok.Click += (_, _) =>
        {
            if (combo.SelectedItem is string prog && !string.IsNullOrWhiteSpace(prog)
                && !_settings.ClipboardExcludePrograms.Contains(prog, StringComparer.OrdinalIgnoreCase))
            {
                _settings.ClipboardExcludePrograms.Add(prog);
                RefreshExcludeEditor();
            }

            win.Close();
        };
        cancel.Click += (_, _) => win.Close();
        win.ShowDialog();
    }

    /// <summary>刷新「倒计时」编辑器列表</summary>
    private void RefreshCountdownEditor()
    {
        try
        {
            CountdownEditorHost.Children.Clear();
            var store = new QuickPalette.Infrastructure.Storage.CountdownStore(_repository.DataDirectory, _logger);
            foreach (var item in store.GetItems())
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
                row.Children.Add(new TextBlock
                {
                    Text = item.Yearly
                        ? $"{item.Name}（{item.Month}月{item.Day}日 每年）"
                        : $"{item.Name}（{item.Year}年{item.Month}月{item.Day}日）",
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    MaxWidth = 380,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
                var del = new Button
                {
                    Content = "移除",
                    Width = 52,
                    Height = 22,
                    Margin = new Thickness(10, 0, 0, 0),
                    Cursor = Cursors.Hand,
                };
                var targetId = item.Id;
                del.Click += (_, _) =>
                {
                    store.Remove(targetId);
                    RefreshCountdownEditor();
                };
                row.Children.Add(del);
                CountdownEditorHost.Children.Add(row);
            }

            if (CountdownEditorHost.Children.Count == 0)
            {
                CountdownEditorHost.Children.Add(new TextBlock
                {
                    Text = "（内置元旦/劳动节/国庆节/圣诞节首次启动自动生成）",
                    FontSize = 11,
                    Foreground = (Brush)FindResource("TextDim2"),
                });
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Refresh countdown editor failed");
        }
    }

    private void CountdownAdd_Click(object sender, RoutedEventArgs e)
    {
        var win = new CountdownAddWindow { Owner = this };
        if (win.ShowDialog() == true && !string.IsNullOrWhiteSpace(win.EventName))
        {
            var store = new QuickPalette.Infrastructure.Storage.CountdownStore(_repository.DataDirectory, _logger);
            store.Add(new QuickPalette.Infrastructure.Storage.CountdownStore.CountdownItem
            {
                Name = win.EventName,
                Month = win.EventDate.Month,
                Day = win.EventDate.Day,
                Yearly = win.Yearly,
                Year = win.EventDate.Year,
            });
            RefreshCountdownEditor();
        }
    }

    #endregion

    #endregion

    #region 应用管理

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var query = SearchBox.Text.Trim().ToLowerInvariant();

        if (string.IsNullOrEmpty(query))
        {
            _filteredApps = new List<AppItem>(_allApps);
        }
        else
        {
            _filteredApps = _allApps
                .Where(a => a.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                            a.Path.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                            a.Aliases.Any(alias => alias.Contains(query, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        AppsDataGrid.ItemsSource = _filteredApps;
        StatusText.Text = UiText.Format("Settings.StatusFiltered", _filteredApps.Count, _allApps.Count);
    }

    private async void AddApp_Click(object sender, RoutedEventArgs e)
    {
        var addWindow = new AddAppWindow { Owner = this };
        if (addWindow.ShowDialog() == true && addWindow.Result != null)
        {
            await _repository.AddAsync(addWindow.Result);
            _allApps.Add(addWindow.Result);
            SearchBox_TextChanged(SearchBox, null!);
            _logger.Information("Added app: {Name}", addWindow.Result.Name);
        }
    }

    /// <summary>批量导入：复用首次向导的扫描/勾选/导入界面（开始菜单/注册表/UWP），导入后刷新列表与主面板</summary>
    private async void ImportApps_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var wizard = new FirstRunWindow(
                _repository, new FilterService(_settings), _logger, _settings.Hotkey, importMode: true)
            {
                Owner = this
            };
            wizard.ShowDialog();

            // 刷新本页列表 + 通知主面板刷新应用池
            _allApps = await _repository.GetAllAsync();
            SearchBox_TextChanged(SearchBox, null!);
            _onAppsImported?.Invoke();
            _logger.Information("Import wizard closed");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Open import wizard failed");
        }
    }

    private async void EditApp_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is not AppItem app)
        {
            return;
        }

        // 编辑窗口在草稿上工作：取消 = 对 app 零副作用；
        // 保存由编辑窗口异步完成（SavedToRepository），否则此处补存
        var editWindow = new EditAppWindow(app, _repository) { Owner = this };
        if (editWindow.ShowDialog() == true)
        {
            if (!editWindow.SavedToRepository)
            {
                await _repository.UpdateAsync(app);
            }

            AppsDataGrid.Items.Refresh();
            _logger.Information("Updated app: {Name}", app.Name);
        }
    }

    private async void DeleteApp_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is not AppItem app)
        {
            return;
        }

        var result = MessageBox.Show(
            UiText.Format("Settings.DeleteConfirm", app.Name),
            UiText.T("Settings.DeleteConfirmTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result == MessageBoxResult.Yes)
        {
            await _repository.DeleteAsync(app.Id);
            _allApps.Remove(app);
            SearchBox_TextChanged(SearchBox, null!);
            _logger.Information("Deleted app: {Name}", app.Name);
        }
    }

    #endregion

    #region 主题（即时预览 + 回显）

    private void ThemeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        var theme = GetSelectedTheme();
        _settings.Theme = theme;
        ApplyThemePreview(theme);
        _logger.Information("Theme preview: {Theme}", theme);
    }

    private string GetSelectedTheme()
    {
        if (ThemeLight.IsChecked == true)
        {
            return "light";
        }

        return ThemeDark.IsChecked == true ? "dark" : "system";
    }

    /// <summary>
    /// 立即应用主题（不等保存）：替换应用级主题字典
    /// </summary>
    private void ApplyThemePreview(string theme)
    {
        var resolved = string.Equals(theme, "system", StringComparison.OrdinalIgnoreCase)
            ? GetSystemTheme()
            : theme;

        var uri = new Uri(
            string.Equals(resolved, "light", StringComparison.OrdinalIgnoreCase)
                ? "Themes/LightTheme.xaml"
                : "Themes/DarkTheme.xaml",
            UriKind.Relative);

        var app = Application.Current;
        if (app == null)
        {
            return;
        }

        var merged = app.Resources.MergedDictionaries;
        for (var i = 0; i < merged.Count; i++)
        {
            // 只认主题字典本体（2.7.0 收紧：原 Contains("Theme") 会把 Styles/Controls.xaml 误当主题换掉）
            var source = merged[i].Source?.OriginalString ?? string.Empty;
            if (source.EndsWith("DarkTheme.xaml", StringComparison.OrdinalIgnoreCase)
                || source.EndsWith("LightTheme.xaml", StringComparison.OrdinalIgnoreCase))
            {
                merged[i] = new ResourceDictionary { Source = uri };
                return;
            }
        }

        merged.Insert(0, new ResourceDictionary { Source = uri });
    }

    /// <summary>
    /// 读取系统应用主题（AppsUseLightTheme）
    /// </summary>
    private static string GetSystemTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("AppsUseLightTheme");
            return value is int i && i == 1 ? "light" : "dark";
        }
        catch (Exception)
        {
            return "dark";
        }
    }

    #endregion

    #region MaxResults

    private void MaxResultsSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || MaxResultsHint == null)
        {
            return;
        }

        var value = (int)MaxResultsSlider.Value;
        _settings.MaxResults = value;
        MaxResultsHint.Text = UiText.Format("Settings.MaxResultsHint", value);
    }

    #endregion

    #region 过滤规则

    private void KeywordsAdd_Click(object sender, RoutedEventArgs e)
    {
        AddFilterEntry(_settings.FilterKeywords, KeywordsInput, KeywordsList);
    }

    private void KeywordsRemove_Click(object sender, RoutedEventArgs e)
    {
        RemoveFilterEntry(_settings.FilterKeywords, KeywordsList);
    }

    private void PathsAdd_Click(object sender, RoutedEventArgs e)
    {
        AddFilterEntry(_settings.FilterPaths, PathsInput, PathsList);
    }

    private void PathsRemove_Click(object sender, RoutedEventArgs e)
    {
        RemoveFilterEntry(_settings.FilterPaths, PathsList);
    }

    private void WhitelistAdd_Click(object sender, RoutedEventArgs e)
    {
        AddFilterEntry(_settings.Whitelist, WhitelistInput, WhitelistItems);
    }

    private void WhitelistRemove_Click(object sender, RoutedEventArgs e)
    {
        RemoveFilterEntry(_settings.Whitelist, WhitelistItems);
    }

    /// <summary>
    /// 向过滤列表添加条目（去空、去重）
    /// </summary>
    private void AddFilterEntry(List<string> target, TextBox input, ListBox list)
    {
        var value = input.Text.Trim();
        if (string.IsNullOrEmpty(value))
        {
            MessageBox.Show(UiText.T("Settings.FilterEmptyInput"),
                UiText.T("Common.Hint"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (target.Any(x => string.Equals(x, value, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(UiText.T("Settings.FilterDuplicate"),
                UiText.T("Common.Hint"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        target.Add(value);
        input.Clear();
        list.ItemsSource = null;
        list.ItemsSource = target;
    }

    /// <summary>
    /// 从过滤列表删除所选条目
    /// </summary>
    private void RemoveFilterEntry(List<string> target, ListBox list)
    {
        if (list.SelectedItem is not string selected)
        {
            return;
        }

        target.Remove(selected);
        list.ItemsSource = null;
        list.ItemsSource = target;
    }

    #endregion

    #region 备份与恢复

    private BackupService GetBackupService()
    {
        return _backupService ??= new BackupService(GetDataDirectory(), _logger);
    }

    /// <summary>
    /// 数据目录（优先 JsonRepository.DataDirectory，缺失时回退 %APPDATA%\QuickPalette）
    /// </summary>
    private string GetDataDirectory()
    {
        var dir = _repository.DataDirectory;
        return string.IsNullOrWhiteSpace(dir)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "QuickPalette")
            : dir;
    }

    private async void BackupNow_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await GetBackupService().CreateBackupAsync();
            var backupsDir = Path.Combine(GetDataDirectory(), "backups");
            BackupStatusText.Text = UiText.Format("Settings.BackupOk", backupsDir);
            MessageBox.Show(UiText.Format("Settings.BackupOk", backupsDir),
                UiText.T("Common.Hint"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Manual backup failed");
            BackupStatusText.Text = UiText.Format("Settings.BackupFailed", ex.Message);
            MessageBox.Show(UiText.Format("Settings.BackupFailed", ex.Message),
                UiText.T("Common.Error"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void ExportBackup_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new SaveFileDialog
            {
                FileName = "quickpalette-backup.json",
                Filter = UiText.T("Settings.ExportFilter"),
                DefaultExt = ".json"
            };

            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            await GetBackupService().ExportAsync(dialog.FileName);
            BackupStatusText.Text = UiText.Format("Settings.ExportOk", dialog.FileName);
            MessageBox.Show(UiText.Format("Settings.ExportOk", dialog.FileName),
                UiText.T("Common.Hint"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Export backup failed");
            BackupStatusText.Text = UiText.Format("Settings.ExportFailed", ex.Message);
            MessageBox.Show(UiText.Format("Settings.ExportFailed", ex.Message),
                UiText.T("Common.Error"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void ImportBackup_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new OpenFileDialog
            {
                Filter = UiText.T("Settings.ExportFilter"),
                CheckFileExists = true
            };

            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            // 导入前提示：将覆盖当前数据；BackupService.ImportAsync 内部会自动备份
            var confirm = MessageBox.Show(
                UiText.T("Settings.ImportConfirm"),
                UiText.T("Settings.ImportConfirmTitle"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes)
            {
                return;
            }

            await GetBackupService().ImportAsync(dialog.FileName);
            BackupStatusText.Text = UiText.T("Settings.ImportOk");
            MessageBox.Show(UiText.T("Settings.ImportOk"),
                UiText.T("Common.Hint"), MessageBoxButton.OK, MessageBoxImage.Information);

            // 导入后重载设置与列表
            await LoadDataAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Import backup failed");
            BackupStatusText.Text = UiText.Format("Settings.ImportFailed", ex.Message);
            MessageBox.Show(UiText.Format("Settings.ImportFailed", ex.Message),
                UiText.T("Common.Error"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void RestoreLatest_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var latest = await GetBackupService().GetLatestBackupAsync();
            if (string.IsNullOrWhiteSpace(latest))
            {
                MessageBox.Show(UiText.T("Settings.RestoreNoBackup"),
                    UiText.T("Common.Hint"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // 二次确认（展示备份文件路径）
            var confirm = MessageBox.Show(
                UiText.Format("Settings.RestoreConfirm", latest),
                UiText.T("Settings.RestoreConfirmTitle"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes)
            {
                return;
            }

            await GetBackupService().RestoreFromBackupAsync(latest);
            BackupStatusText.Text = UiText.T("Settings.RestoreOk");
            MessageBox.Show(UiText.T("Settings.RestoreOk"),
                UiText.T("Common.Hint"), MessageBoxButton.OK, MessageBoxImage.Information);

            // 恢复后重载设置与列表
            await LoadDataAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Restore from latest backup failed");
            BackupStatusText.Text = UiText.Format("Settings.RestoreFailed", ex.Message);
            MessageBox.Show(UiText.Format("Settings.RestoreFailed", ex.Message),
                UiText.T("Common.Error"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenDataDir_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = GetDataDirectory();
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\""));
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Open data directory failed");
            MessageBox.Show(ex.Message, UiText.T("Common.Error"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>关于页：打开 GitHub 仓库</summary>
    private void AboutGithub_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://github.com/sprmorn/QuickPalette") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Open GitHub link failed");
        }
    }

    /// <summary>工具箱：立即检测已插入的 U盘</summary>
    private void UsbCheckNow_Click(object sender, RoutedEventArgs e)
    {
        if (_onUsbCheckRequested == null)
        {
            MessageBox.Show("U盘检测服务未就绪，请重启应用后重试。",
                UiText.T("Common.Error"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _onUsbCheckRequested.Invoke();
    }

    #endregion

    #region 文件搜索

    private void RebuildIndex_Click(object sender, RoutedEventArgs e)
    {
        if (_fileSearchManager == null)
        {
            return;
        }

        var confirm = MessageBox.Show(
            UiText.T("Settings.RebuildIndexConfirm"),
            UiText.T("Settings.RebuildIndexTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm == MessageBoxResult.Yes)
        {
            _fileSearchManager.RequestRebuild();
            UpdateFileSearchStatus();
        }
    }

    /// <summary>
    /// 刷新文件搜索状态文字
    /// </summary>
    private void UpdateFileSearchStatus()
    {
        if (FileSearchStatusText == null)
        {
            return;
        }

        if (_fileSearchManager == null)
        {
            FileSearchStatusText.Text = UiText.T("Settings.FileSearchUnavailable");
            RebuildIndexButton.IsEnabled = false;
            return;
        }

        var status = _fileSearchManager.Status;
        var text = status switch
        {
            FileIndexStatus.Disabled => UiText.T("Settings.FileSearchDisabled"),
            FileIndexStatus.Starting => UiText.T("Settings.FileSearchStarting"),
            FileIndexStatus.Ready => UiText.Format("Settings.FileSearchReady", _fileSearchManager.IndexedCount),
            FileIndexStatus.NeedsElevation => UiText.T("Settings.FileSearchElevation"),
            FileIndexStatus.NoIndex => UiText.T("Settings.FileSearchNoIndex"),
            FileIndexStatus.Error => UiText.T("Settings.FileSearchError"),
            _ => string.Empty
        };
        FileSearchStatusText.Text = text;
        RebuildIndexButton.IsEnabled = status is FileIndexStatus.Ready or FileIndexStatus.Error;
    }

    #endregion

    #region 通用设置

    private void ResetSettings_Click(object sender, RoutedEventArgs e)
    {
        var result = MessageBox.Show(
            UiText.T("Settings.ResetConfirm"),
            UiText.T("Settings.ResetConfirmTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (result != MessageBoxResult.Yes)
        {
            return;
        }

        // 完整重置：设置对象 + 所有控件 + 主题预览 + 热键注册，全部回到默认值
        _settings = new Settings();
        ApplySettingsToUI();
        ApplyThemePreview(_settings.Theme);

        if (_hotkeyService.RegisterHotkey(_settings.Hotkey, _onHotkeyPressed))
        {
            _registrationChanged = true;
            HotkeyRecorder.RegisteredHotkey = _settings.Hotkey;
        }

        _logger.Information("Settings reset to defaults");
        MessageBox.Show(UiText.Format("Settings.ResetDone", _settings.Hotkey),
            UiText.T("Common.Hint"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>
    /// 读取注册表判断当前是否已启用开机自启
    /// </summary>
    private static bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(RunValueName) != null;
        }
        catch (Exception ex)
        {
            // 读取失败按未启用处理
            Debug.WriteLine(ex.Message);
            return false;
        }
    }

    /// <summary>
    /// 写入/删除注册表 Run 键，实现开机自启
    /// </summary>
    private void ApplyAutoStart(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (enabled)
            {
                var exePath = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exePath))
                {
                    _logger.Warning("Cannot enable autostart: exe path unavailable");
                    return;
                }

                key.SetValue(RunValueName, $"\"{exePath}\"");
            }
            else
            {
                key.DeleteValue(RunValueName, false);
            }

            _logger.Information("AutoStart {State}", enabled ? "enabled" : "disabled");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to update autostart");
            MessageBox.Show(ex.Message, UiText.T("Common.Hint"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    #endregion

    #region AI 助手（2.8.0 第一阶段：DeepSeek）

    /// <summary>刷新 AI 状态与密钥状态文案；绝不显示已保存密钥的明文。</summary>
    private void RefreshAiStatus()
    {
        if (AiStatusText is null || AiKeyStatusText is null) return;

        var hasSavedKey = _aiSecrets.HasSecret(AiChatService.DeepSeekSecretName);
        var enteredKey = AiApiKeyBox.Password.Length > 0;
        var enabled = AiEnabledCheckBox.IsChecked == true;

        AiKeyStatusText.Text = enteredKey
            ? "已输入新密钥。点击底部「保存」后写入（Windows DPAPI 加密）；保存前不会替换旧密钥。"
            : hasSavedKey
                ? "已保存密钥（Windows DPAPI，当前用户范围加密）。输入新值可替换；明文不会显示或写入设置 JSON。"
                : "尚未设置密钥。请粘贴 DeepSeek 官方 API Key（以 sk- 开头）。";
        AiClearKeyButton.IsEnabled = hasSavedKey && !enteredKey;

        AiStatusText.Text = !enabled
            ? "AI 已关闭。OCR 结果窗不显示 AI 入口，原有功能不受影响。"
            : enteredKey || hasSavedKey
                ? "AI 已启用。需要在 OCR 结果窗点击「AI 解读」，再在 AI 窗口点击发送。"
                : "AI 已启用，但尚未保存 API Key。保存 Key 后才能发起请求。";
    }

    private void RefreshAiVisionStatus()
    {
        if (AiVisionStatusText is null) return;
        var hasSavedKey = _aiSecrets.HasSecret(AiChatService.DeepSeekSecretName);
        var enteredKey = AiApiKeyBox.Password.Length > 0;
        var enabled = AiEnabledCheckBox.IsChecked == true && AiVisionEnabledCheckBox.IsChecked == true;

        AiVisionStatusText.Text = !enabled
            ? "AI 看图已关闭。OCR 结果窗不显示「AI 看图」入口，不影响已有 AI 解读功能。"
            : enteredKey || hasSavedKey
                ? "AI 看图已启用，复用上方 DeepSeek API Key；看图固定使用 deepseek-flash，发送后按 DeepSeek token 用量计费。"
                : "AI 看图已启用，但尚未保存 DeepSeek API Key。保存 Key 后才能发送截图。";
    }

    private void AiApiKeyBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        RefreshAiStatus();
        RefreshAiVisionStatus();
    }

    private void AiClearKey_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!_aiSecrets.HasSecret(AiChatService.DeepSeekSecretName)) return;
            var result = MessageBox.Show(this,
                "确定清除已保存的 DeepSeek API Key 吗？\n清除后需要重新填写并保存 Key 才能使用 AI。",
                "清除 AI 密钥", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result != MessageBoxResult.Yes) return;

            _aiSecrets.Delete(AiChatService.DeepSeekSecretName);
            AiApiKeyBox.Password = string.Empty;
            AiTestStatusText.Text = string.Empty;
            RefreshAiStatus();
            RefreshAiVisionStatus();
            _logger.Information("AI API key cleared by user");
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Clear AI key failed");
            MessageBox.Show(ex.Message, "清除 AI 密钥", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void AiTestButton_Click(object sender, RoutedEventArgs e)
    {
        if (_aiTestRunning) return;

        var key = AiApiKeyBox.Password.Length > 0
            ? AiApiKeyBox.Password
            : _aiSecrets.Load(AiChatService.DeepSeekSecretName);
        if (string.IsNullOrWhiteSpace(key))
        {
            AiTestStatusText.Text = "请先输入并保存 DeepSeek API Key，再测试连接。";
            return;
        }

        _aiTestRunning = true;
        AiTestButton.IsEnabled = false;
        AiTestStatusText.Text = "正在测试 DeepSeek 连接…";
        try
        {
            var service = new AiChatService(_repository.DataDirectory, _logger, () => _settings);
            var response = await service.TestDeepSeekAsync(key, AiModelNameBox.Text, AiApiUrlBox.Text);
            AiTestStatusText.Text = response.Success
                ? "连接成功，DeepSeek 返回正常。"
                : "连接失败：" + response.ErrorMessage;
        }
        catch (Exception ex)
        {
            AiTestStatusText.Text = "连接失败：" + ex.Message;
        }
        finally
        {
            _aiTestRunning = false;
            AiTestButton.IsEnabled = true;
        }
    }

    /// <summary>把 AI 区的界面值写入待保存的 _settings（不含 API Key）。</summary>
    private void CollectAiSettingsFromUi()
    {
        _settings.AiEnabled = AiEnabledCheckBox.IsChecked == true;
        _settings.AiApiBaseUrl = string.IsNullOrWhiteSpace(AiApiUrlBox.Text)
            ? DeepSeekChatClient.DefaultBaseUrl
            : AiApiUrlBox.Text.Trim();
        _settings.AiModel = string.IsNullOrWhiteSpace(AiModelNameBox.Text)
            ? DeepSeekChatClient.DefaultModel
            : AiModelNameBox.Text.Trim();
        _settings.AiVisionEnabled = AiVisionEnabledCheckBox.IsChecked == true;
        _settings.AiCustomPrompts = AiCustomPromptSanitizer.Normalize(_aiCustomPromptsDraft);
    }

    private void RefreshAiCustomPromptList()
    {
        if (AiCustomPromptList is null) return;
        AiCustomPromptList.ItemsSource = null;
        AiCustomPromptList.ItemsSource = _aiCustomPromptsDraft;
        AiCustomPromptEmptyText.Visibility = _aiCustomPromptsDraft.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    internal void SeedAiCustomPromptsForTest(IEnumerable<AiCustomPrompt> items)
    {
        _aiCustomPromptsDraft = AiCustomPromptSanitizer.Normalize(items);
        RefreshAiCustomPromptList();
    }

    private void AiCustomPromptEditor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (AiCustomPromptStatusText is not null) AiCustomPromptStatusText.Text = string.Empty;
    }

    private void AiCustomPromptEdit_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not AiCustomPrompt item) return;
        _editingAiCustomPromptId = item.Id;
        AiCustomPromptNameBox.Text = item.Name;
        AiCustomPromptTextBox.Text = item.Prompt;
        AiCustomPromptSaveButton.Content = "保存修改";
        AiCustomPromptCancelEditButton.Visibility = Visibility.Visible;
        AiCustomPromptStatusText.Text = $"正在编辑「{item.Name}」";
        AiCustomPromptNameBox.Focus();
    }

    private void AiCustomPromptCancelEdit_Click(object sender, RoutedEventArgs e)
    {
        ResetAiCustomPromptEditor();
        AiCustomPromptStatusText.Text = string.Empty;
    }

    private void AiCustomPromptDelete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not AiCustomPrompt item) return;
        _aiCustomPromptsDraft.RemoveAll(p => p.Id == item.Id);
        if (_editingAiCustomPromptId == item.Id) ResetAiCustomPromptEditor();
        RefreshAiCustomPromptList();
        AiCustomPromptStatusText.Text = $"已删除「{item.Name}」（点击底部「保存」后生效）";
    }

    private void AiCustomPromptSave_Click(object sender, RoutedEventArgs e)
    {
        var name = (AiCustomPromptNameBox.Text ?? string.Empty)
            .Replace('\r', ' ').Replace('\n', ' ').Trim();
        var prompt = (AiCustomPromptTextBox.Text ?? string.Empty)
            .Replace("\r\n", "\n").Replace('\r', '\n').Trim();

        if (name.Length == 0)
        {
            AiCustomPromptStatusText.Text = "请填写显示名称。";
            return;
        }
        if (prompt.Length == 0)
        {
            AiCustomPromptStatusText.Text = "请填写提示词。";
            return;
        }
        if (name.Length > AiCustomPromptSanitizer.MaxNameChars)
        {
            AiCustomPromptStatusText.Text = $"显示名称不能超过 {AiCustomPromptSanitizer.MaxNameChars} 字。";
            return;
        }
        if (prompt.Length > AiCustomPromptSanitizer.MaxPromptChars)
        {
            AiCustomPromptStatusText.Text = $"提示词不能超过 {AiCustomPromptSanitizer.MaxPromptChars} 字。";
            return;
        }

        if (_editingAiCustomPromptId is { } editingId)
        {
            var existing = _aiCustomPromptsDraft.FirstOrDefault(p => p.Id == editingId);
            if (existing is null)
            {
                ResetAiCustomPromptEditor();
                AiCustomPromptStatusText.Text = "要修改的选项已不存在。";
                return;
            }
            if (_aiCustomPromptsDraft.Any(p => p.Id != editingId &&
                    string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                AiCustomPromptStatusText.Text = "已存在同名选项，请换一个名称。";
                return;
            }
            existing.Name = name;
            existing.Prompt = prompt;
            ResetAiCustomPromptEditor();
            RefreshAiCustomPromptList();
            AiCustomPromptStatusText.Text = $"已修改「{name}」（点击底部「保存」后生效）";
            return;
        }

        if (_aiCustomPromptsDraft.Count >= AiCustomPromptSanitizer.MaxCount)
        {
            AiCustomPromptStatusText.Text = $"最多添加 {AiCustomPromptSanitizer.MaxCount} 条自定义选项。";
            return;
        }
        if (_aiCustomPromptsDraft.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            AiCustomPromptStatusText.Text = "已存在同名选项，请换一个名称或直接编辑已有项。";
            return;
        }

        _aiCustomPromptsDraft.Add(new AiCustomPrompt { Name = name, Prompt = prompt });
        ResetAiCustomPromptEditor();
        RefreshAiCustomPromptList();
        AiCustomPromptStatusText.Text = $"已添加「{name}」（点击底部「保存」后生效）";
    }

    private void ResetAiCustomPromptEditor()
    {
        _editingAiCustomPromptId = null;
        AiCustomPromptNameBox.Text = string.Empty;
        AiCustomPromptTextBox.Text = string.Empty;
        AiCustomPromptSaveButton.Content = "添加选项";
        AiCustomPromptCancelEditButton.Visibility = Visibility.Collapsed;
    }

    /// <summary>仅在用户输入了新密钥时覆盖旧值；空输入 = 不改密钥。清除有独立按钮。</summary>
    private void PersistAiKeyFromUi()
    {
        var entered = AiApiKeyBox.Password.Trim();
        if (entered.Length > 0)
        {
            _aiSecrets.Save(AiChatService.DeepSeekSecretName, entered);
            AiApiKeyBox.Password = string.Empty;
            _logger.Information("AI API key saved with DPAPI (value not logged)");
        }
    }

    #endregion

    #region 窗口操作

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // 保存：收集所有控件状态
            _settings.AutoStart = AutoStartCheckBox.IsChecked == true;
            _settings.ShowDemoOnStartup = ShowDemoOnStartupCheckBox.IsChecked == true;

            // 中键轮盘（2.4.0；黑名单列表绑定 _settings.WheelBlacklist，增删即时生效）
            _settings.WheelEnabled = WheelEnabledCheckBox.IsChecked == true;
            _settings.WheelTriggerButton = (WheelTriggerCombo.SelectedItem as ComboBoxItem)?.Tag is string wheelTag ? wheelTag : "Middle";
            _settings.WheelSensitivity = (int)WheelSensitivitySlider.Value;
            _settings.WheelCustomSlotA = string.IsNullOrWhiteSpace(WheelSlotABox.Text) ? null : WheelSlotABox.Text.Trim();
            _settings.WheelCustomSlotB = string.IsNullOrWhiteSpace(WheelSlotBBox.Text) ? null : WheelSlotBBox.Text.Trim();

            // 内置扇区停用（2.5.0）：未勾选者入停用清单
            _settings.WheelDisabledBuiltins.Clear();
            foreach (var (box, id) in new (System.Windows.Controls.Primitives.ToggleButton, string)[]
                     {
                         (WheelItemSearch, "search"), (WheelItemShelf, "shelf"), (WheelItemShot, "shot"),
                         (WheelItemRecord, "record"), (WheelItemSettings, "settings"), (WheelItemHome, "home"),
                     })
            {
                if (box.IsChecked != true)
                {
                    _settings.WheelDisabledBuiltins.Add(id);
                }
            }
            _settings.FileSearchEnabled = FileSearchCheckBox.IsChecked == true;
            _settings.PreviewEnabled = PreviewCheckBox.IsChecked == true;
            _settings.DeepSeekSearchEnabled = DeepSeekCheckBox.IsChecked == true;
            _settings.MaxResults = (int)MaxResultsSlider.Value;
            _settings.FilterSystemComponents = FilterSystemComponentsCheckBox.IsChecked == true;
            _settings.Hotkey = HotkeyRecorder.Hotkey;
            _settings.Theme = GetSelectedTheme();

            // 截图
            _settings.ScreenshotHotkey = string.IsNullOrWhiteSpace(ScreenshotHotkeyRecorder.Hotkey)
                ? "Alt+D"
                : ScreenshotHotkeyRecorder.Hotkey.Trim();
            _settings.ScreenshotSmartSelect = ScreenshotSmartCheckBox.IsChecked == true;
            _settings.ScreenshotSaveDir = ScreenshotSaveDirBox.Text.Trim();
            _settings.ScreenshotFileNameTemplate = string.IsNullOrWhiteSpace(ScreenshotTemplateBox.Text)
                ? QuickPalette.Screenshot.Output.FileNameTemplate.DefaultTemplate
                : ScreenshotTemplateBox.Text.Trim();
            _settings.ScreenshotDefaultTool = (ScreenshotToolBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "rect";
            _settings.ScreenshotColorFormat = (ScreenshotFormatBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "hex";
            _settings.ScreenshotMosaicGranularity = (int)ScreenshotMosaicSlider.Value;

            // 工具箱
            _settings.TopmostToolEnabled = TopmostToolCheckBox.IsChecked == true;
            _settings.TopmostHotkey = string.IsNullOrWhiteSpace(TopmostHotkeyRecorder.Hotkey)
                ? "Alt+F"
                : TopmostHotkeyRecorder.Hotkey.Trim();
            _settings.UsbAssistantEnabled = UsbAssistantCheckBox.IsChecked == true;

            // 启动器首页模块开关
            _settings.HomeShowPinned = HomePinnedCheckBox.IsChecked == true;
            _settings.HomeShowRecentFiles = HomeRecentFilesCheckBox.IsChecked == true;
            _settings.HomeShowQuickActions = HomeQuickActionsCheckBox.IsChecked == true;
            _settings.FolderJumpEnabled = HomeFolderJumpCheckBox.IsChecked == true;
            _settings.HomeShowTodo = HomeTodoCheckBox.IsChecked == true;
            _settings.HomeShowCountdown = HomeCountdownCheckBox.IsChecked == true;
            _settings.HomeShowClipboard = HomeClipboardCheckBox.IsChecked == true;
            _settings.HomeShowRecentShots = HomeRecentShotsCheckBox.IsChecked == true;
            _settings.HomeShowFolders = HomeFoldersCheckBox.IsChecked == true;
            _settings.AttachmentEnabled = AttachmentCheckBox.IsChecked == true;
            _settings.QueryActionsEnabled = QueryActionsCheckBox.IsChecked == true;
            _settings.HomeShowMappedFolder = HomeMappedFolderCheckBox.IsChecked == true;
            _settings.HomeMappedFolder = MappedFolderBox.Text.Trim();

            // 超级中转窗
            _settings.ClipboardHistoryEnabled = ClipboardHistoryCheckBox.IsChecked == true;
            _settings.ClipboardHotkey = string.IsNullOrWhiteSpace(ClipboardHotkeyRecorder.Hotkey)
                ? "Alt+V"
                : ClipboardHotkeyRecorder.Hotkey.Trim();
            _settings.DragDockEnabled = DragDockCheckBox.IsChecked == true;
            // 排除程序列表由编辑器实时维护（RefreshExcludeEditor/ExcludeAdd_Click）
            _settings.AttachmentWindowSeconds = (AttachmentWindowBox.SelectedItem as ComboBoxItem)?.Tag is string tag
                && int.TryParse(tag, out var sec) ? sec : 10;

            // 小助手：链接助手
            _settings.LinkAssistantEnabled = LinkAssistantCheckBox.IsChecked == true;
            _settings.LinkCatMeeting = LinkCatMeetingCheckBox.IsChecked == true;
            _settings.LinkCatRemote = LinkCatRemoteCheckBox.IsChecked == true;
            _settings.LinkCatCloud = LinkCatCloudCheckBox.IsChecked == true;
            _settings.LinkCatDownload = LinkCatDownloadCheckBox.IsChecked == true;
            _settings.LinkCatMedia = LinkCatMediaCheckBox.IsChecked == true;
            _settings.LinkCatWeb = LinkCatWebCheckBox.IsChecked == true;
            _settings.LinkCatOther = LinkCatOtherCheckBox.IsChecked == true;
            if (int.TryParse((LinkDedupBox.SelectedItem as ComboBoxItem)?.Tag as string, out var dedupMinutes))
            {
                _settings.LinkDedupMinutes = dedupMinutes;
            }

            _settings.LinkSmartJump = LinkSmartJumpCheckBox.IsChecked == true;

            // 录屏
            if (int.TryParse((RecordFpsBox.SelectedItem as ComboBoxItem)?.Tag as string, out var recordFps))
            {
                _settings.RecordFps = recordFps;
            }

            _settings.RecordMicEnabled = RecordMicCheckBox.IsChecked == true;
            _settings.RecordSystemAudioEnabled = RecordSystemAudioCheckBox.IsChecked == true;
            _settings.RecordSaveDir = RecordSaveDirBox.Text.Trim();
            _settings.RecordFileNameTemplate = string.IsNullOrWhiteSpace(RecordTemplateBox.Text)
                ? "录屏_yyyyMMdd_HHmmss"
                : RecordTemplateBox.Text.Trim();

            // AI 助手（2.8.0）：模型/地址/开关进 settings.json；API Key 只走 DPAPI 密钥文件
            CollectAiSettingsFromUi();

            // 热键一致性：保存时统一注册 _settings.Hotkey；
            // 注册失败则中止保存（避免运行注册与 settings.json 不一致）
            if (!_hotkeyService.RegisterHotkey(_settings.Hotkey, _onHotkeyPressed))
            {
                MessageBox.Show(UiText.T("Hotkey.RegisterFailed"),
                    UiText.T("Common.Error"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _registrationChanged = true;
            HotkeyRecorder.RegisteredHotkey = _settings.Hotkey;

            PersistAiKeyFromUi();
            await _repository.SaveAsync(_settings);

            // 已持久化，关闭时无需回滚
            _registrationChanged = false;
            _saved = true;

            // 应用开机自启（写入/删除注册表 Run 键）
            ApplyAutoStart(_settings.AutoStart);

            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to save settings");
            MessageBox.Show(UiText.Format("Settings.SaveFailed", ex.Message),
                UiText.T("Common.Error"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    /// <summary>重建截图下拉项（保持当前选择；文案随语言）</summary>
    private void FillScreenshotCombos()
    {
        var tools = new (string Value, string Key)[]
        {
            ("rect", "Settings.Screenshot.Tool.Rectangle"),
            ("ellipse", "Settings.Screenshot.Tool.Ellipse"),
            ("arrow", "Settings.Screenshot.Tool.Arrow"),
            ("brush", "Settings.Screenshot.Tool.Brush"),
            ("highlight", "Settings.Screenshot.Tool.Highlight"),
            ("text", "Settings.Screenshot.Tool.Text"),
            ("mosaic", "Settings.Screenshot.Tool.Mosaic")
        };
        var currentTool = (ScreenshotToolBox.SelectedItem as ComboBoxItem)?.Tag as string ?? _settings.ScreenshotDefaultTool;
        ScreenshotToolBox.Items.Clear();
        foreach (var (value, key) in tools)
        {
            var item = new ComboBoxItem { Content = UiText.T(key), Tag = value };
            ScreenshotToolBox.Items.Add(item);
            if (value == currentTool)
            {
                item.IsSelected = true;
            }
        }

        var formats = new (string Value, string Label)[]
        {
            ("hex", "HEX  #FF8800"),
            ("rgb", "RGB  rgb(255, 136, 0)"),
            ("hsl", "HSL  hsl(32, 100%, 50%)")
        };
        var currentFormat = (ScreenshotFormatBox.SelectedItem as ComboBoxItem)?.Tag as string ?? _settings.ScreenshotColorFormat;
        ScreenshotFormatBox.Items.Clear();
        foreach (var (value, label) in formats)
        {
            var item = new ComboBoxItem { Content = label, Tag = value };
            ScreenshotFormatBox.Items.Add(item);
            if (value == currentFormat)
            {
                item.IsSelected = true;
            }
        }
    }

    /// <summary>浏览录屏保存目录</summary>
    private void RecordBrowse_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "录屏保存目录"
            };
            if (dialog.ShowDialog(this) == true)
            {
                RecordSaveDirBox.Text = dialog.FolderName;
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Browse record dir failed");
        }
    }

    /// <summary>浏览截图保存目录（系统文件夹选择对话框）</summary>
    private void ScreenshotBrowse_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = UiText.T("Settings.ScreenshotSaveDir")
            };
            if (dialog.ShowDialog(this) == true)
            {
                ScreenshotSaveDirBox.Text = dialog.FolderName;
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Browse screenshot folder failed");
        }
    }

    // ── 中键轮盘（2.4.0）──

    /// <summary>开关即时生效（2.7.0 Q1-B）：仅把被拨动的那一项写入 _settings 并立即保存，
    /// 然后回调 App 重载应用。文本框/热键/Chip 多选组仍走底部"保存"。
    /// 2.7.1：按 sender 只提交一项（原全量写 19 字段会连带落盘他项）；自启补注册表同步
    /// （原只写 settings 不写 Run 键=开关'坏了'：关窗重开回跳）。</summary>
    private async void SwitchToggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        try
        {
            if (sender is not FrameworkElement fe)
            {
                return;
            }

            switch (fe.Name)
            {
                case "AutoStartCheckBox": _settings.AutoStart = AutoStartCheckBox.IsChecked == true; break;
                case "ShowDemoOnStartupCheckBox": _settings.ShowDemoOnStartup = ShowDemoOnStartupCheckBox.IsChecked == true; break;
                case "WheelEnabledCheckBox": _settings.WheelEnabled = WheelEnabledCheckBox.IsChecked == true; break;
                case "FileSearchCheckBox": _settings.FileSearchEnabled = FileSearchCheckBox.IsChecked == true; break;
                case "PreviewCheckBox": _settings.PreviewEnabled = PreviewCheckBox.IsChecked == true; break;
                case "DeepSeekCheckBox": _settings.DeepSeekSearchEnabled = DeepSeekCheckBox.IsChecked == true; break;
                case "AiEnabledCheckBox": _settings.AiEnabled = AiEnabledCheckBox.IsChecked == true; break;
                case "AiVisionEnabledCheckBox": _settings.AiVisionEnabled = AiVisionEnabledCheckBox.IsChecked == true; break;
                case "FilterSystemComponentsCheckBox": _settings.FilterSystemComponents = FilterSystemComponentsCheckBox.IsChecked == true; break;
                case "ScreenshotSmartCheckBox": _settings.ScreenshotSmartSelect = ScreenshotSmartCheckBox.IsChecked == true; break;
                case "TopmostToolCheckBox": _settings.TopmostToolEnabled = TopmostToolCheckBox.IsChecked == true; break;
                case "UsbAssistantCheckBox": _settings.UsbAssistantEnabled = UsbAssistantCheckBox.IsChecked == true; break;
                case "ClipboardHistoryCheckBox": _settings.ClipboardHistoryEnabled = ClipboardHistoryCheckBox.IsChecked == true; break;
                case "DragDockCheckBox": _settings.DragDockEnabled = DragDockCheckBox.IsChecked == true; break;
                case "LinkAssistantCheckBox": _settings.LinkAssistantEnabled = LinkAssistantCheckBox.IsChecked == true; break;
                case "LinkSmartJumpCheckBox": _settings.LinkSmartJump = LinkSmartJumpCheckBox.IsChecked == true; break;
                case "AttachmentCheckBox": _settings.AttachmentEnabled = AttachmentCheckBox.IsChecked == true; break;
                case "QueryActionsCheckBox": _settings.QueryActionsEnabled = QueryActionsCheckBox.IsChecked == true; break;
                case "HomeMappedFolderCheckBox": _settings.HomeShowMappedFolder = HomeMappedFolderCheckBox.IsChecked == true; break;
                case "RecordMicCheckBox": _settings.RecordMicEnabled = RecordMicCheckBox.IsChecked == true; break;
                case "RecordSystemAudioCheckBox": _settings.RecordSystemAudioEnabled = RecordSystemAudioCheckBox.IsChecked == true; break;
                default: return;
            }

            await _repository.SaveAsync(_settings);

            // 自启=注册表 Run 键（2.7.1 补）：settings 与注册表必须双写，否则关窗重开回跳
            if (fe.Name == "AutoStartCheckBox")
            {
                ApplyAutoStart(_settings.AutoStart);
            }

            if (fe.Name == "AiEnabledCheckBox" || fe.Name == "AiVisionEnabledCheckBox")
            {
                RefreshAiStatus();
                RefreshAiVisionStatus();
            }

            _onSettingsApplied?.Invoke();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Switch save failed");
        }
    }

    private void WheelSensitivitySlider_OnChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (WheelSensitivityText != null)
        {
            WheelSensitivityText.Text = $"{(int)WheelSensitivitySlider.Value} px";
        }
    }

    private void WheelSlotAFile_Click(object sender, RoutedEventArgs e) => PickWheelPath(WheelSlotABox, fileOnly: true);

    private void WheelSlotAFolder_Click(object sender, RoutedEventArgs e) => PickWheelPath(WheelSlotABox, fileOnly: false);

    private void WheelSlotBFile_Click(object sender, RoutedEventArgs e) => PickWheelPath(WheelSlotBBox, fileOnly: true);

    private void WheelSlotBFolder_Click(object sender, RoutedEventArgs e) => PickWheelPath(WheelSlotBBox, fileOnly: false);

    private void PickWheelPath(TextBox box, bool fileOnly)
    {
        try
        {
            if (fileOnly)
            {
                var dialog = new Microsoft.Win32.OpenFileDialog { Title = "选择文件或软件" };
                if (dialog.ShowDialog(this) == true)
                {
                    box.Text = dialog.FileName;
                }
            }
            else
            {
                var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "选择文件夹" };
                if (dialog.ShowDialog(this) == true)
                {
                    box.Text = dialog.FolderName;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Wheel slot browse failed");
        }
    }

    private void WheelBlacklistAdd_Click(object sender, RoutedEventArgs e)
    {
        AddFilterEntry(_settings.WheelBlacklist, WheelBlacklistInput, WheelBlacklistList);
    }

    private void WheelBlacklistRemove_Click(object sender, RoutedEventArgs e)
    {
        RemoveFilterEntry(_settings.WheelBlacklist, WheelBlacklistList);
    }

    /// <summary>3 秒后采集当时的前台程序进程名加入黑名单（点击后切到目标软件等待即可）</summary>
    private void WheelBlacklistCapture_Click(object sender, RoutedEventArgs e)
    {
        var btn = (Button)sender;
        var left = 3;
        btn.IsEnabled = false;
        btn.Content = $"{left}…";
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            left--;
            if (left > 0)
            {
                btn.Content = $"{left}…";
                return;
            }

            timer.Stop();
            btn.Content = "3秒后采集前台程序";
            btn.IsEnabled = true;
            try
            {
                var hwnd = GetForegroundWindow();
                GetWindowThreadProcessId(hwnd, out var pid);
                using var p = Process.GetProcessById((int)pid);
                if (string.Equals(p.ProcessName, "QuickPalette.App", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                if (!_settings.WheelBlacklist.Any(x => string.Equals(x, p.ProcessName, StringComparison.OrdinalIgnoreCase)))
                {
                    _settings.WheelBlacklist.Add(p.ProcessName);
                    WheelBlacklistList.Items.Refresh();
                }
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Wheel blacklist capture failed");
            }
        };
        timer.Start();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    /// <summary>最大化/还原（2.7.1 真可缩放）；内容列有 MaxWidth=900 防行长失控</summary>
    private void MaximizeButton_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    /// <summary>未保存检查（2.7.1 取消→关闭语义）：开关=即时生效无需检查；
    /// 文本框/Chip/热键属'保存制'，关窗前比对一遭，有差异就提示。</summary>
    private bool HasUnsavedChanges()
    {
        try
        {
            if ((AiEnabledCheckBox.IsChecked == true) != _settings.AiEnabled)
            {
                return true;
            }

            var savedAiUrl = string.IsNullOrWhiteSpace(_settings.AiApiBaseUrl)
                ? DeepSeekChatClient.DefaultBaseUrl
                : _settings.AiApiBaseUrl.Trim();
            if (!string.Equals(AiApiUrlBox.Text.Trim(), savedAiUrl, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var savedAiModel = string.IsNullOrWhiteSpace(_settings.AiModel)
                ? DeepSeekChatClient.DefaultModel
                : _settings.AiModel.Trim();
            if (!string.Equals(AiModelNameBox.Text.Trim(), savedAiModel, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (AiApiKeyBox.Password.Length > 0)
            {
                return true; // 输入了新密钥但还没保存
            }

            if ((AiVisionEnabledCheckBox.IsChecked == true) != _settings.AiVisionEnabled)
            {
                return true;
            }

            if (!AiCustomPromptListsEqual(_aiCustomPromptsDraft, _settings.AiCustomPrompts))
            {
                return true;
            }
            if (!string.IsNullOrEmpty(AiCustomPromptNameBox.Text) || !string.IsNullOrEmpty(AiCustomPromptTextBox.Text))
            {
                return true; // 正在编辑但还没点「添加选项」/「保存修改」
            }

            if (!string.Equals(WheelSlotABox.Text?.Trim(), _settings.WheelCustomSlotA ?? string.Empty, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(WheelSlotBBox.Text?.Trim(), _settings.WheelCustomSlotB ?? string.Empty, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (WheelBlacklistList.Items.Count != _settings.WheelBlacklist.Count)
            {
                return true;
            }

            if (!string.Equals(MappedFolderBox.Text?.Trim(), _settings.HomeMappedFolder ?? string.Empty, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Chip 多选组（链接分类/首页模块/轮盘扇区）与热键录制器
            return ChipDiffers() || HotkeyDiffers();
        }
        catch
        {
            return false;
        }
    }

    private static bool AiCustomPromptListsEqual(
        IReadOnlyList<AiCustomPrompt> draft, IReadOnlyList<AiCustomPrompt>? saved)
    {
        saved ??= Array.Empty<AiCustomPrompt>();
        if (draft.Count != saved.Count) return false;
        for (var i = 0; i < draft.Count; i++)
        {
            if (draft[i].Id != saved[i].Id || draft[i].Name != saved[i].Name || draft[i].Prompt != saved[i].Prompt)
            {
                return false;
            }
        }
        return true;
    }

    private bool ChipDiffers()
    {
        (System.Windows.Controls.Primitives.ToggleButton, bool)[] pairs =
        {
            (LinkCatMeetingCheckBox, _settings.LinkCatMeeting),
            (LinkCatRemoteCheckBox, _settings.LinkCatRemote),
            (LinkCatCloudCheckBox, _settings.LinkCatCloud),
            (LinkCatDownloadCheckBox, _settings.LinkCatDownload),
            (LinkCatMediaCheckBox, _settings.LinkCatMedia),
            (LinkCatWebCheckBox, _settings.LinkCatWeb),
            (LinkCatOtherCheckBox, _settings.LinkCatOther),
            (HomePinnedCheckBox, _settings.HomeShowPinned),
            (HomeRecentFilesCheckBox, _settings.HomeShowRecentFiles),
            (HomeQuickActionsCheckBox, _settings.HomeShowQuickActions),
            (HomeFolderJumpCheckBox, _settings.FolderJumpEnabled),
            (HomeTodoCheckBox, _settings.HomeShowTodo),
            (HomeCountdownCheckBox, _settings.HomeShowCountdown),
            (HomeClipboardCheckBox, _settings.HomeShowClipboard),
            (HomeRecentShotsCheckBox, _settings.HomeShowRecentShots),
            (HomeFoldersCheckBox, _settings.HomeShowFolders),
        };
        foreach (var (box, saved) in pairs)
        {
            if ((box.IsChecked == true) != saved)
            {
                return true;
            }
        }

        return false;
    }

    private bool HotkeyDiffers() =>
        !string.Equals(HotkeyRecorder.Hotkey?.Trim(), _settings.Hotkey, StringComparison.OrdinalIgnoreCase)
        || !string.Equals(ScreenshotHotkeyRecorder.Hotkey?.Trim(), _settings.ScreenshotHotkey, StringComparison.OrdinalIgnoreCase)
        || !string.Equals(TopmostHotkeyRecorder.Hotkey?.Trim(), _settings.TopmostHotkey, StringComparison.OrdinalIgnoreCase)
        || !string.Equals(ClipboardHotkeyRecorder.Hotkey?.Trim(), _settings.ClipboardHotkey, StringComparison.OrdinalIgnoreCase);

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        // 2.7.1：取消→关闭语义——保存制项（文本/Chip/热键）有未保存改动时如实提示
        if (HasUnsavedChanges())
        {
            var r = MessageBox.Show(this,
                "有未保存的修改（文本框 / 多选组 / 快捷键）。\n开关类已即时生效无需保存。\n\n丢弃这些修改并关闭？",
                "轻启 - 设置", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
            if (r != MessageBoxResult.OK)
            {
                return;
            }
        }

        _saved = false;
        DialogResult = false;
        Close();
    }

    /// <summary>
    /// 窗口关闭：停掉 DispatcherTimer（修窗口泄漏）；
    /// 未保存时恢复原主题预览，若注册已改动则恢复原热键注册
    /// </summary>
    private void OnWindowClosed()
    {
        _fileStatusTimer.Stop();

        if (_saved)
        {
            return;
        }

        // 主题预览回滚
        ApplyThemePreview(_originalTheme);

        // 热键注册回滚（仅当会话中改过注册才需要）
        if (_registrationChanged)
        {
            if (_hotkeyService.RegisterHotkey(_originalHotkey, _onHotkeyPressed))
            {
                _logger.Information("Hotkey registration restored to: {Hotkey}", _originalHotkey);
            }
            else
            {
                _logger.Warning("Failed to restore original hotkey: {Hotkey}", _originalHotkey);
            }

            _registrationChanged = false;
        }
    }

    #endregion
}
