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
            // 兜底（2.3.1）：WebView2 运行时缺失 → 静默用默认浏览器打开同一页后关闭，
            // 不弹任何提示（用户要求 Win10 场景"自动跳转浏览器即可"）。
            _logger.Warning(ex, "WebView2 init failed, fallback to default browser");
            OpenExternalPath(DemoPagePath);

            // 无 WebView2 机器只烦一次（2.3.1）：兜底弹过浏览器即自动关闭"启动时显示"，
            // 下次启动不再弹（想再看：托盘菜单/主面板 F1；或设置→通用→启动行为重新勾选）。
            _settings.ShowDemoOnStartup = false;
            _ = SaveSettingsAsync();
            Close();
        }
    }

    /// <summary>用系统默认程序打开本地文件（演示页）。
    /// 2.3.1 根因实证：ShellExecute 不认转义后的 file:/// URI（中文目录 %E8%BD%BB... 即
    /// "找不到文件"，被静默 catch 吞掉=按钮没反应/兜底不弹浏览器）——必须传纯路径；
    /// 再退一步用 explorer.exe 打开（文件关联兜底最稳）。</summary>
    private void OpenExternalPath(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Open demo page failed: {Path}, trying explorer fallback", path);
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
            }
            catch (Exception ex2)
            {
                _logger.Warning(ex2, "Explorer fallback failed too: {Path}", path);
            }
        }
    }

    /// <summary>打开外部链接（http/https/mailto 等 URL 交给系统浏览器）</summary>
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
        OpenExternalPath(DemoPagePath); // 2.3.1：纯路径（转义 URI 会让 ShellExecute 找不到文件）
    }

    private void CloseBtn_OnClick(object sender, RoutedEventArgs e) => Close();
}
