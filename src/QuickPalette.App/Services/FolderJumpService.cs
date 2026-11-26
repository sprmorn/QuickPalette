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
    private const int CbnEditChange = 5;
    private const uint BmClick = 0x00F5;

    /// <summary>当前前台若是「打开/另存为」对话框，返回其句柄；否则 Zero。
    /// 多窗口选择器弹出前先抓住它（选择器会抢走前台，不能到点击时再取）。</summary>
    public static IntPtr GetActiveDialogHandle()
    {
        var fg = GetForegroundWindow();
        return fg != IntPtr.Zero && ClassName(fg) == "#32770" ? fg : IntPtr.Zero;
    }

    /// <summary>执行跳转到指定目录；返回 null=成功，否则为用户可读的失败原因。
    /// dialog=目标对话框句柄（多窗口选择器场景传入，避免选择器抢焦点后取错前台）。</summary>
    public static string? TryJump(string? targetDir = null, IntPtr? dialog = null)
    {
        try
        {
            var dlg = dialog ?? GetForegroundWindow();
            if (dlg == IntPtr.Zero || !IsWindow(dlg))
            {
                return "对话框已关闭";
            }

            if (ClassName(dlg) != "#32770")
            {
                return "请先打开「打开/另存为」对话框，再按 Ctrl+G";
            }

            // 权限检测：高完整性对话框（如任务管理器）会拒绝普通进程的消息（UIPI）
            if (!Accessible(dlg))
            {
                return "该对话框由高权限程序打开（如任务管理器），消息被系统拦截；请以管理员身份运行轻启后重试";
            }

            var edit = FindFilenameEdit(dlg);
            if (edit == IntPtr.Zero || !IsWindowEnabled(dlg))
            {
                return "未找到该对话框的文件名输入框";
            }

            // 写入目标 = 文件名控件顶层（ComboBoxEx32/ComboBox 优先）：
            // 对话框读取的是顶层控件文本，直接写内部 Edit 不会被 OnOK 感知
            var writeTarget = edit;
            var parent = GetParent(edit);
            if (ClassName(parent) == "ComboBox")
            {
                var grand = GetParent(parent);
                if (ClassName(grand) == "ComboBoxEx32")
                {
                    writeTarget = grand;
                }
                else
                {
                    writeTarget = parent;
                }
            }

            var target = targetDir ?? GetActiveExplorerPath();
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

            if (!SetText(writeTarget, folder, edit, dlg))
            {
                return "写入目标路径失败（对话框可能正忙）";
            }

            // BM_CLICK 点「打开」按钮 = 最接近真实用户的提交（实测比 IDOK 消息可靠）
            var button = GetDlgItem(dlg, IdOk);
            if (button == IntPtr.Zero)
            {
                button = FindButtonByText(dlg, "打开", "Open", "确定", "OK");
            }

            if (button != IntPtr.Zero)
            {
                SendMessageTimeout(button, BmClick, IntPtr.Zero, IntPtr.Zero,
                    SmtoAbortIfHung | SmtoBlock, 1500, out _);
            }
            else
            {
                SendMessageTimeout(dlg, WmCommand, (nint)((IdOk << 16) | BnClicked), IntPtr.Zero,
                    SmtoAbortIfHung | SmtoBlock, 1500, out _);
            }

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
                SendMessageTimeout(writeTarget, WmSetText, IntPtr.Zero, original,
                    SmtoAbortIfHung | SmtoBlock, 1500, out _);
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
        => GetExplorerPaths().FirstOrDefault().Path;

    /// <summary>全部资源管理器窗口的目录（**按 z 序**：最前=最近使用的在先）</summary>
    public static List<(IntPtr Hwnd, string Path)> GetExplorerPaths()
    {
        var result = new List<(IntPtr, string)>();
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null)
            {
                return result;
            }

            dynamic shell = Activator.CreateInstance(shellType)!;
            foreach (dynamic window in shell.Windows())
            {
                try
                {
                    string path = window.Document.Folder.Self.Path;
                    var hwnd = (IntPtr)window.HWND;
                    if (!string.IsNullOrWhiteSpace(path) && System.IO.Directory.Exists(path))
                    {
                        result.Add((hwnd, path));
                    }
                }
                catch
                {
                    // 非资源管理器窗口（浏览器等）跳过
                }
            }

            // 按桌面 z 序排序（最前的窗口=用户最近使用的）
            var zOrder = GetZOrderMap();
            result.Sort((a, b) =>
            {
                var za = zOrder.TryGetValue(a.Item1, out var x) ? x : int.MaxValue;
                var zb = zOrder.TryGetValue(b.Item1, out var y) ? y : int.MaxValue;
                return za.CompareTo(zb);
            });
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Get explorer paths failed");
        }

        return result;
    }

    /// <summary>桌面窗口 z 序映射（小值=最前）</summary>
    private static Dictionary<IntPtr, int> GetZOrderMap()
    {
        var map = new Dictionary<IntPtr, int>();
        var index = 0;
        for (var h = GetTopWindow(IntPtr.Zero); h != IntPtr.Zero; h = GetWindow(h, GwHwndNext))
        {
            map[h] = index++;
            if (index > 2000)
            {
                break;
            }
        }

        return map;
    }

    /// <summary>完整性检查：目标进程完整性级别 ≤ 自己才可发消息（Pane 同款）</summary>
    private static bool Accessible(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        var process = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (process == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var target = GetIntegrity(process);
            var self = GetIntegrity(Process.GetCurrentProcess().Handle);
            return target != uint.MaxValue && self != uint.MaxValue && target <= self;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private static uint GetIntegrity(IntPtr process)
    {
        if (!OpenProcessToken(process, TokenQuery, out var token))
        {
            return uint.MaxValue;
        }

        try
        {
            GetTokenInformation(token, TokenIntegrityLevel, IntPtr.Zero, 0, out var size);
            var bytes = new byte[size];
            var ptr = Marshal.AllocHGlobal((int)size);
            try
            {
                if (!GetTokenInformation(token, TokenIntegrityLevel, ptr, size, out _))
                {
                    return uint.MaxValue;
                }

                // TOKEN_MANDATORY_LABEL → SID → 最后一个子权威即完整性级别
                var label = Marshal.PtrToStructure<TOKEN_MANDATORY_LABEL_RAW>(ptr);
                var sid = label.Label.Sid;
                GetSidSubAuthorityCount(sid); // 确保加载
                var countPtr = GetSidSubAuthorityCount(sid);
                var count = Marshal.ReadByte(countPtr);
                var subAuth = GetSidSubAuthority(sid, (uint)(count - 1));
                return (uint)Marshal.ReadInt32(subAuth);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }
        finally
        {
            CloseHandle(token);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_MANDATORY_LABEL_RAW
    {
        public SID_AND_ATTRIBUTES_RAW Label;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SID_AND_ATTRIBUTES_RAW
    {
        public IntPtr Sid;
        public uint Attributes;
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

    private static bool SetText(IntPtr hwnd, string text, IntPtr editForNotify, IntPtr dialog)
    {
        var ok = SendMessageTimeout(hwnd, WmSetText, IntPtr.Zero, text,
            SmtoAbortIfHung | SmtoBlock, 1500, out _);
        if (ok == IntPtr.Zero)
        {
            return false;
        }

        // 关键一步（Pane 同款）：WM_SETTEXT 不产生编辑通知，对话框仍缓存旧文件名，
        // 提交的是旧值——必须手动发 CBN_EDITCHANGE 让它感知文件名已改，导航才会发生。
        // 通知目标=对话框（拥有窗口），id=文件名组合框 id。
        var combo = GetParent(editForNotify);
        var notifyId = ClassName(combo) == "ComboBox" ? GetDlgCtrlID(combo) : GetDlgCtrlID(hwnd);
        SendMessageTimeout(dialog, WmCommand, (nint)((notifyId << 16) | CbnEditChange), hwnd,
            SmtoAbortIfHung | SmtoBlock, 1500, out _);
        return true;
    }

    /// <summary>按文本找按钮（"打开/Open/确定/OK"），兜底 IDOK</summary>
    private static IntPtr FindButtonByText(IntPtr dialog, params string[] texts)
    {
        var found = IntPtr.Zero;
        EnumChildWindows(dialog, (child, _) =>
        {
            if (ClassName(child) == "Button" && IsWindowVisible(child))
            {
                var sb = new StringBuilder(64);
                SendMessageTimeout(child, WmGetText, (IntPtr)63, sb, SmtoAbortIfHung | SmtoBlock, 200, out _);
                var label = sb.ToString();
                foreach (var t in texts)
                {
                    if (label.StartsWith(t, StringComparison.OrdinalIgnoreCase))
                    {
                        found = child;
                        return false;
                    }
                }
            }

            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static string ClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(128);
        GetClassName(hwnd, sb, 128);
        return sb.ToString();
    }

    private const uint SmtoAbortIfHung = 0x0002;
    private const uint SmtoBlock = 0x0001;
    private const uint GwHwndNext = 2;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenQuery = 0x0008;
    private const int TokenIntegrityLevel = 25;

    [DllImport("user32.dll")]
    private static extern IntPtr GetTopWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("kernel32.dll")]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr tokenHandle, int tokenInformationClass, IntPtr tokenInformation, uint tokenInformationLength, out uint returnLength);

    [DllImport("advapi32.dll")]
    private static extern IntPtr GetSidSubAuthorityCount(IntPtr pSid);

    [DllImport("advapi32.dll")]
    private static extern IntPtr GetSidSubAuthority(IntPtr pSid, uint nSubAuthority);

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
