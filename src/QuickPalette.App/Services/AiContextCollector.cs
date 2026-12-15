namespace QuickPalette.App.Services;

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using QuickPalette.Domain.Models;

/// <summary>一次上下文快照：只包含当前内存中可取得的、用户可见的少量上下文（不落盘）。</summary>
public sealed record AiContextSnapshot(
    string? ClipboardText,
    bool ClipboardSkippedByExclusion,
    string? ForegroundApp,
    string? ForegroundTitle,
    string? RecentOcrText);

/// <summary>
/// 第三阶段上下文采集：
/// - 当前剪贴板文本（遵守 ClipboardExcludePrograms；被排除程序的当前内容也不读取为上下文）
/// - 最后一个非轻启前台窗口的进程名与窗口标题（只读元数据，不读取窗口内部内容）
/// - 最近一次 OCR 文本（由 App 内存持有，本次会话有效）
/// 不读 UI Automation 选中文字、不读浏览器标签/页面、不落盘。
/// </summary>
public static class AiContextCollector
{
    public static AiContextSnapshot Capture(Settings settings, IntPtr foregroundHwnd, string? recentOcrText)
    {
        string? clip = null;
        var clipSkipped = false;
        try
        {
            if (System.Windows.Clipboard.ContainsText())
            {
                var owner = ClipboardLinkMonitor.GetClipboardOwnerName();
                if (IsExcluded(owner, settings))
                {
                    clipSkipped = true;
                }
                else
                {
                    var text = System.Windows.Clipboard.GetText();
                    if (!string.IsNullOrWhiteSpace(text)) clip = text;
                }
            }
        }
        catch
        {
            // 剪贴板被占用等：没有剪贴板上下文，不影响提问
        }

        string? app = null;
        string? title = null;
        try
        {
            if (foregroundHwnd != IntPtr.Zero)
            {
                GetWindowThreadProcessId(foregroundHwnd, out var pid);
                if (pid != 0)
                {
                    using var process = Process.GetProcessById((int)pid);
                    app = process.ProcessName + ".exe";
                }
                title = ReadWindowTitle(foregroundHwnd);
            }
        }
        catch
        {
            // 进程退出/无法读取等：没有前台上下文
        }

        return new AiContextSnapshot(
            clip,
            clipSkipped,
            string.IsNullOrWhiteSpace(app) ? null : app,
            string.IsNullOrWhiteSpace(title) ? null : title,
            string.IsNullOrWhiteSpace(recentOcrText) ? null : recentOcrText);
    }

    private static bool IsExcluded(string? owner, Settings settings)
    {
        if (string.IsNullOrWhiteSpace(owner)) return false;
        var list = settings.ClipboardExcludePrograms;
        if (list is null || list.Count == 0) return false;
        return list.Any(p => string.Equals(p?.Trim(), owner.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static string? ReadWindowTitle(IntPtr hwnd)
    {
        try
        {
            var buffer = new StringBuilder(512);
            var ok = SendMessageTimeout(hwnd, WmGetText, (IntPtr)buffer.Capacity, buffer,
                SmtoAbortIfHung, 200, out _);
            if (ok == IntPtr.Zero) return null;
            var title = new string(buffer.ToString().Where(ch => !char.IsControl(ch)).ToArray()).Trim();
            if (title.Length > 200) title = title[..200] + "…";
            return title.Length == 0 ? null : title;
        }
        catch
        {
            return null;
        }
    }

    private const uint WmGetText = 0x000D;
    private const uint SmtoAbortIfHung = 0x0002;

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd, uint msg, IntPtr wParam, StringBuilder lParam,
        uint flags, uint timeout, out IntPtr result);
}
