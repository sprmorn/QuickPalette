namespace QuickPalette.App.Services;

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>
/// 文件对话框跳转（Ctrl+G）：在"打开/另存为"对话框里一键跳到资源管理器当前打开的文件夹。
/// 原理（Pane 同款消息魔法）：向对话框"文件名"编辑框写入 `目标目录\` 并发送 IDOK，
/// 系统对话框把它当导航消费；导航完成后把原文件名写回（不借剪贴板、不发全局按键）。
/// </summary>
public static class FolderJumpService
{
    private const uint WmGetText = 0x000D;
    private const uint WmSetText = 0x000C;
    private const uint WmCommand = 0x0111;
    private const int IdOk = 1;
    private const int BnClicked = 0;

    /// <summary>执行跳转；返回 null=成功，否则为用户可读的失败原因</summary>
    public static string? TryJump()
    {
        try
        {
            var dialog = GetForegroundWindow();
            if (dialog == IntPtr.Zero || ClassName(dialog) != "#32770")
            {
                return "请先打开「打开/另存为」对话框，再按 Ctrl+G";
            }

            var edit = FindFilenameEdit(dialog);
            if (edit == IntPtr.Zero || !IsWindowEnabled(dialog))
            {
                return "未找到该对话框的文件名输入框";
            }

            var target = GetActiveExplorerPath();
            if (target == null)
            {
                return "没有打开的资源管理器窗口（先在资源管理器里打开目标文件夹）";
            }

            var original = GetText(edit);
            if (original == null || original.Length > 32767)
            {
                return "读取文件名框失败";
            }

            // 尾斜杠明确表示目录，避免被当文件名提交
            var folder = target.EndsWith('\\') ? target : target + "\\";

            if (!SetText(edit, folder))
            {
                return "写入目标路径失败（对话框可能正忙）";
            }

            var button = GetDlgItem(dialog, IdOk);
            SendMessageTimeout(dialog, WmCommand, (nint)((IdOk << 16) | BnClicked), button,
                SmtoAbortIfHung | SmtoBlock, 1500, out _);

            // 等导航消费完（文件名框文本离开目标值即认为已导航），最长 2s
            var navigated = false;
            var deadline = Environment.TickCount64 + 2000;
            while (IsWindow(edit) && Environment.TickCount64 < deadline)
            {
                var now = GetText(edit);
                if (now != null && now != folder)
                {
                    navigated = true;
                    break;
                }

                Thread.Sleep(20);
            }

            // 还原用户预填的文件名
            if (IsWindow(edit))
            {
                SetText(edit, original);
            }

            return navigated ? null : "对话框未响应跳转（可能正忙，稍后重试）";
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Folder jump failed");
            return "跳转失败：" + ex.Message;
        }
    }

    /// <summary>活动资源管理器窗口的当前目录（Shell COM）</summary>
    public static string? GetActiveExplorerPath()
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null)
            {
                return null;
            }

            dynamic shell = Activator.CreateInstance(shellType)!;
            foreach (dynamic window in shell.Windows())
            {
                try
                {
                    string path = window.Document.Folder.Self.Path;
                    if (!string.IsNullOrWhiteSpace(path) && System.IO.Directory.Exists(path))
                    {
                        return path;
                    }
                }
                catch
                {
                    // 非资源管理器窗口（浏览器等）跳过
                }
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Get explorer path failed");
        }

        return null;
    }

    /// <summary>找"文件名"编辑框：标准 ID 0x480 优先，其次组合框内 Edit，再次首个可见 Edit</summary>
    private static IntPtr FindFilenameEdit(IntPtr dialog)
    {
        var byId = IntPtr.Zero;
        var inCombo = IntPtr.Zero;
        var anyEdit = IntPtr.Zero;

        EnumChildWindows(dialog, (child, _) =>
        {
            if (ClassName(child) == "Edit" && IsWindowVisible(child) && IsWindowEnabled(child))
            {
                if (GetDlgCtrlID(child) == 0x480)
                {
                    byId = child;
                    return false;
                }

                if (inCombo == IntPtr.Zero && ClassName(GetParent(child)) == "ComboBox")
                {
                    inCombo = child;
                }

                if (anyEdit == IntPtr.Zero)
                {
                    anyEdit = child;
                }
            }

            return true;
        }, IntPtr.Zero);

        return byId != IntPtr.Zero ? byId : inCombo != IntPtr.Zero ? inCombo : anyEdit;
    }

    private static string? GetText(IntPtr hwnd)
    {
        var sb = new StringBuilder(32768);
        var ok = SendMessageTimeout(hwnd, WmGetText, (nint)sb.Capacity, sb,
            SmtoAbortIfHung | SmtoBlock, 500, out _);
        return ok == IntPtr.Zero ? null : sb.ToString();
    }

    private static bool SetText(IntPtr hwnd, string text)
    {
        var ok = SendMessageTimeout(hwnd, WmSetText, IntPtr.Zero, text,
            SmtoAbortIfHung | SmtoBlock, 1500, out _);
        return ok != IntPtr.Zero;
    }

    private static string ClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(128);
        GetClassName(hwnd, sb, 128);
        return sb.ToString();
    }

    private const uint SmtoAbortIfHung = 0x0002;
    private const uint SmtoBlock = 0x0001;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetDlgCtrlID(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDlgItem(IntPtr hDlg, int nIDDlgItem);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, StringBuilder lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, string lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);
}
