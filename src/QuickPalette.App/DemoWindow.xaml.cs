namespace QuickPalette.App;

using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using QuickPalette.Domain.Contracts;
using QuickPalette.Domain.Models;
using Serilog;

/// <summary>
/// 使用提示窗（2.1.0）：内嵌官方演示网页（demo\index.html + demo\assets），
/// WebView2 原样呈现（滚轮翻页/动画全保留）。WebView2 运行时缺失时自动回退
/// 默认浏览器打开同一页，功能不丢。入口：首启后自动弹、托盘菜单"使用提示"、主面板 F1。
/// </summary>
public partial class DemoWindow : Window
{
    private readonly Settings _settings;
    private readonly ISettingsRepository _repository;
    private readonly ILogger _logger;

    public DemoWindow(Settings settings, ISettingsRepository repository, ILogger logger)
    {
        InitializeComponent();
        _settings = settings;
        _repository = repository;
        _logger = logger;

        DontShowAgainBox.IsChecked = !_settings.ShowDemoOnStartup;
        Loaded += async (_, _) => await InitAsync();
    }

    /// <summary>演示页路径（安装目录 demo\index.html）</summary>
    public static string DemoPagePath => Path.Combine(AppContext.BaseDirectory, "demo", "index.html");

    private async Task InitAsync()
    {
        try
        {
            if (!File.Exists(DemoPagePath))
            {
                _logger.Warning("Demo page missing: {Path}", DemoPagePath);
                MessageBox.Show(this, $"未找到演示网页：{DemoPagePath}", "轻启 · 使用提示",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // WebView2 运行时缺失 → 该行抛异常 → 走兜底
            _ = CoreWebView2Environment.GetAvailableBrowserVersionString();

            // 用户数据目录必须显式指定到可写位置（默认落在 exe 旁——装进 Program Files
            // 等受保护目录即写不进 → CreateAsync 失败 → 窗口闪退。2.1.0 实证根因）
            var userData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuickPalette", "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, userData);
            await Web.EnsureCoreWebView2Async(env);

            // 外链（官网/GitHub/邮箱）交给系统浏览器，不留在提示窗里
            Web.CoreWebView2.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                OpenExternal(e.Uri);
            };

            Web.CoreWebView2.Navigate(new Uri(DemoPagePath).AbsoluteUri);
        }
        catch (Exception ex)
        {
            // 兜底：WebView2 运行时缺失/初始化失败 → 默认浏览器打开同一页
            _logger.Warning(ex, "WebView2 init failed, fallback to default browser");
            OpenExternal(new Uri(DemoPagePath).AbsoluteUri);
            Close();
        }
    }

    private static void OpenExternal(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private void DontShowAgainBox_OnChanged(object sender, RoutedEventArgs e)
    {
        _settings.ShowDemoOnStartup = DontShowAgainBox.IsChecked != true;
        _ = SaveSettingsAsync();
    }

    private async Task SaveSettingsAsync()
    {
        try
        {
            await _repository.SaveAsync(_settings);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Save demo settings failed");
        }
    }

    private void OpenInBrowserBtn_OnClick(object sender, RoutedEventArgs e)
    {
        OpenExternal(new Uri(DemoPagePath).AbsoluteUri);
    }

    private void CloseBtn_OnClick(object sender, RoutedEventArgs e) => Close();
}
