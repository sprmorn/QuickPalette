namespace QuickPalette.App.Services;

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using QuickPalette.Domain.Models;
using Serilog;

/// <summary>
/// 中键轮盘服务（2.4.0，零钩子形态）：30ms 轮询 GetAsyncKeyState(触发键)+GetCursorPos
/// 实现"按住+移动→轮盘→松开触发"（游戏标点轮盘交互）。
/// 【反作弊哲学延续】不装任何全局钩子、不注入、不吃输入——快按=原生中键行为完全保留，
/// 按住并移动超过阈值才唤轮盘；命中黑名单（FPS/CAD/浏览器等中键重度场景）直接跳过。
/// 场景自适应：光标下窗口→置顶/最小化/截图该窗口；资源管理器选中文件→投进中转窗/
/// 复制路径/复制文件；另留两个用户自定义扇区（文件夹/软件/文件）。
/// </summary>
public sealed class RadialWheelService : IDisposable
{
    private readonly Func<Settings> _getSettings;
    private readonly ILogger _logger;
    private readonly Action _showPalette;
    private readonly Action _openSettings;
    private readonly Action _takeScreenshot;
    private readonly Action _toggleRecording;
    private readonly Action _showClipboardWindow;
    private readonly Action<List<string>> _addFilesToShelf;

    private DispatcherTimer? _poll;
    private RadialWheelWindow? _wheel;

    private bool _pressed;
    private bool _opened;
    private bool _suppressed; // 本轮按压被黑名单抑制
    private int _startX, _startY;
    private double _scale = 1.0; // 按下点所在显示器的 DPI 倍率（物理px→DIP 换算）

    private IntPtr _ctxHwnd;              // 光标下根窗口（窗口场景）
    private List<string> _ctxFiles = new(); // 资源管理器选中文件（文件场景）

    public RadialWheelService(
        Func<Settings> getSettings,
        ILogger logger,
        Action showPalette,
        Action openSettings,
        Action takeScreenshot,
        Action toggleRecording,
        Action showClipboardWindow,
        Action<List<string>> addFilesToShelf,
        Action<byte[]> recordImageToShelf)
    {
        _getSettings = getSettings;
        _logger = logger;
        _showPalette = showPalette;
        _openSettings = openSettings;
        _takeScreenshot = takeScreenshot;
        _toggleRecording = toggleRecording;
        _showClipboardWindow = showClipboardWindow;
        _addFilesToShelf = addFilesToShelf;
        _recordImageToShelf = recordImageToShelf;
    }

    public void Start()
    {
        if (_poll != null)
        {
            return;
        }

        _poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        _poll.Tick += (_, _) => Tick();
        _poll.Start();
        _logger.Information("RadialWheel started (poll-only, 30ms, no hooks)");
    }

    public void Stop()
    {
        _poll?.Stop();
        _poll = null;
        try
        {
            _wheel?.Hide();
            _wheel?.Close();
        }
        catch
        {
        }

        _wheel = null;
    }

    public void Dispose() => Stop();

    private void Tick()
    {
        try
        {
            var s = _getSettings();
            if (!s.WheelEnabled)
            {
                return;
            }

            var vk = s.WheelTriggerButton switch
            {
                "X1" => 0x05,
                "X2" => 0x06,
                _ => 0x04, // Middle
            };
            var down = (GetAsyncKeyState(vk) & 0x8000) != 0;

            if (down && !_pressed)
            {
                // 记录按下点（游戏式：轮盘圆心=按下点）
                GetCursorPos(out var p0);
                _startX = p0.X;
                _startY = p0.Y;
                _scale = GetScaleAt(_startX, _startY); // 2.4.1：DPI 换算——否则 150% 缩放下轮盘偏心
                _pressed = true;
                _opened = false;
                _suppressed = false;
                _ctxHwnd = IntPtr.Zero;
                _ctxFiles = new List<string>();
            }
            else if (down && _pressed && !_opened && !_suppressed)
            {
                GetCursorPos(out var p1);
                var dist = Math.Sqrt((((p1.X - _startX) * (p1.X - _startX)) + ((p1.Y - _startY) * (p1.Y - _startY))) * 1.0);
                if (dist >= Math.Max(6, s.WheelSensitivity))
                {
                    if (!DetectContextAndOpen(s, p1.X, p1.Y))
                    {
                        _suppressed = true;
                    }
                }
            }
            else if (down && _opened)
            {
                GetCursorPos(out var p2);
                var dx = (p2.X - _startX) / _scale;
                var dy = (p2.Y - _startY) / _scale;
                _wheel?.UpdateSelection(dx, dy, Math.Sqrt((dx * dx) + (dy * dy)));
            }
            else if (!down && _pressed)
            {
                // 松开：有选中则触发，否则取消（快按/中心松开=原生中键语义不受影响）
                if (_opened && _wheel != null)
                {
                    var action = _wheel.SelectedAction;
                    _wheel.HideWheel();
                    if (action != null)
                    {
                        Dispatch(action);
                    }
                }

                _pressed = false;
                _opened = false;
                _suppressed = false;
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "RadialWheel tick failed");
        }
    }

    /// <summary>上下文探测 + 开轮盘。返回 false=被黑名单抑制（本轮不再弹）</summary>
    private bool DetectContextAndOpen(Settings s, int cx, int cy)
    {
        // 1) 光标下根窗口 + 其进程（黑名单判定）
        var hit = WindowFromPoint(new POINT { X = cx, Y = cy });
        var root = hit == IntPtr.Zero ? IntPtr.Zero : GetAncestor(hit, 2 /* GA_ROOT */);
        var procName = GetProcessName(root);
        if (WheelBlacklist.IsBlocked(procName, s.WheelBlacklist))
        {
            _logger.Information("RadialWheel suppressed by blacklist: {Proc}", procName);
            return false;
        }

        _ctxHwnd = root;

        // 2) 资源管理器选中文件（Shell COM；桌面/第三方管理器读不到则降级通用）
        _ctxFiles = TryGetExplorerSelection(root);

        // 3) 扇区装配（通用 + 场景覆盖 + 自定义槽）
        var slots = BuildSlots(s);
        _logger.Information("RadialWheel slots: {Slots}",
            string.Join(" | ", slots.Select(x => x.Title + "[" + (x.IconSource != null ? "shell" : x.IconKey ?? "text") + "]")));
        var hub = _ctxFiles.Count > 0 ? $"文件 {_ctxFiles.Count} 个"
            : _ctxHwnd != IntPtr.Zero ? ShortProcName(procName)
            : "轻启轮盘";

        _wheel ??= new RadialWheelWindow();
        _wheel.HubText = hub;
        _wheel.BuildSectors(slots);
        _wheel.ShowAt(_startX / _scale, _startY / _scale); // 物理px→DIP（2.4.1 根治偏心）
        _opened = true;
        _logger.Information("RadialWheel opened hub={Hub} proc={Proc} files={Files}", hub, procName, _ctxFiles.Count);
        return true;
    }

    /// <summary>自定义槽（2.7.1）：已配置→显示真实名称与 Shell 图标（文件夹/文件/软件本尊）；
    /// 未配置→占位"自定义 A/B"+ 文件夹图标。</summary>
    private static WheelSlot CustomSlot(string? path, string fallbackTitle, string actionId)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new WheelSlot(fallbackTitle, "usb-folder", actionId);
        }

        var p = path.Trim();
        var name = System.IO.Path.GetFileName(p.TrimEnd('\\', '/'));
        if (string.IsNullOrEmpty(name))
        {
            name = p;
        }

        System.Windows.Media.ImageSource? icon = null;
        try
        {
            icon = ShellIconCache.Get(p);
        }
        catch
        {
        }

        return new WheelSlot(name, null, actionId, icon);
    }

    private IReadOnlyList<WheelSlot> BuildSlots(Settings s)
    {
        // 顺时针自正上：↑ ↗ → ↘ ↓ ↙ ← ↖
        var slots = new List<WheelSlot>
        {
            new("搜索", null, "search"),
            new("中转窗", "module-clipboard", "shelf"),
            new("截图", "nav-screenshot", "shot"),
            new("录屏", "rec-dot", "record"),
            CustomSlot(s.WheelCustomSlotA, "自定义 A", "customA"),
            CustomSlot(s.WheelCustomSlotB, "自定义 B", "customB"),
            new("设置", "nav-setting", "settings"),
            new("主面板", null, "home"), // 2.5.1：按用户要求 替换'使用提示'→'打开主启动器主页'
        };

        if (_ctxFiles.Count > 0)
        {
            slots[0] = new WheelSlot("投进中转窗", "module-clipboard", "addshelf");
            slots[1] = new WheelSlot("复制路径", "module-doc", "copypath");
            slots[2] = new WheelSlot("复制文件", "copy", "copyfiles");
        }
        else if (_ctxHwnd != IntPtr.Zero)
        {
            slots[0] = new WheelSlot("置顶窗口", "pin", "topmost");
            slots[1] = new WheelSlot("截图该窗口", "nav-screenshot", "shotwindow");
            slots[2] = new WheelSlot("最小化", null, "minimize");
        }

        // 2.5.0：用户停用的内置扇区 → 空槽（不响应、方向布局不动）
        for (var i = 0; i < slots.Count; i++)
        {
            if (s.WheelDisabledBuiltins.Contains(slots[i].ActionId))
            {
                slots[i] = new WheelSlot(string.Empty, null, "none");
            }
        }

        return slots;
    }

    private void Dispatch(string action)
    {
        try
        {
            _logger.Information("RadialWheel dispatch: {Action}", action);
            switch (action)
            {
                case "search":
                case "home":
                    _showPalette();
                    Toast("已打开主面板");
                    break;
                case "shelf":
                    _showClipboardWindow();
                    Toast("已打开超级中转窗");
                    break;
                case "shot":
                    _takeScreenshot();
                    Toast("请框选截图区域");
                    break;
                case "record":
                    _toggleRecording();
                    Toast(_recordingHintStopped ? "已停止录屏" : "已开始录屏");
                    _recordingHintStopped = !_recordingHintStopped;
                    break;
                case "settings":
                    _openSettings();
                    Toast("已打开设置");
                    break;
                case "customA":
                    OpenCustom(_getSettings().WheelCustomSlotA);
                    Toast("已打开：" + CustomName(_getSettings().WheelCustomSlotA, "自定义 A"));
                    break;
                case "customB":
                    OpenCustom(_getSettings().WheelCustomSlotB);
                    Toast("已打开：" + CustomName(_getSettings().WheelCustomSlotB, "自定义 B"));
                    break;
                case "topmost":
                    var on = WindowTopmostTool.Toggle(_ctxHwnd, _logger);
                    Toast(on == true ? "已置顶窗口" : on == false ? "已取消置顶" : "置顶失败（不支持的窗口）");
                    break;
                case "minimize":
                    if (_ctxHwnd != IntPtr.Zero) ShowWindow(_ctxHwnd, 6 /* SW_MINIMIZE */);
                    Toast("已最小化窗口");
                    break;
                case "shotwindow":
                    CaptureWindow(_ctxHwnd);
                    Toast("已截图该窗口（已投进中转窗）");
                    break;
                case "addshelf":
                    _addFilesToShelf(_ctxFiles);
                    Toast($"已投进中转窗（{_ctxFiles.Count} 个文件）");
                    break;
                case "copypath":
                    Clipboard.SetText(string.Join(Environment.NewLine, _ctxFiles));
                    Toast("已复制路径");
                    break;
                case "copyfiles":
                    var col = new System.Collections.Specialized.StringCollection();
                    col.AddRange(_ctxFiles.ToArray());
                    Clipboard.SetFileDropList(col);
                    Toast("已复制文件");
                    break;
                case "none":
                    break; // 用户停用的空槽（2.5.0）：静默
                default:
                    _logger.Warning("RadialWheel unknown action: {Action}", action);
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "RadialWheel dispatch failed: {Action}", action);
        }
    }

    private bool _recordingHintStopped;

    /// <summary>操作提示：弹在轮盘圆心（视线所在，物理px 坐标）</summary>
    private void Toast(string message) => ToastService.Show(message, _startX, _startY);

    private static void OpenCustom(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        Process.Start(new ProcessStartInfo(path.Trim()) { UseShellExecute = true });
    }

    /// <summary>截取目标窗口区域存图并投进中转窗</summary>
    private void CaptureWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r))
        {
            return;
        }

        var w = r.Right - r.Left;
        var h = r.Bottom - r.Top;
        if (w <= 0 || h <= 0)
        {
            return;
        }

        using var bmp = new System.Drawing.Bitmap(w, h);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(r.Left, r.Top, 0, 0, new System.Drawing.Size(w, h));
        }

        using var ms = new MemoryStream();
        bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        _recordImageToShelf(ms.ToArray());
    }

    /// <summary>由 App 注入：把 PNG 投进超级中转窗（图片条目）</summary>
    private readonly Action<byte[]> _recordImageToShelf;

    /// <summary>自定义槽显示名（提示用）</summary>
    private static string CustomName(string? path, string fallback)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return fallback;
        }

        var name = System.IO.Path.GetFileName(path.Trim().TrimEnd('\\', '/'));
        return string.IsNullOrEmpty(name) ? path.Trim() : name;
    }

    /// <summary>Shell COM 读取资源管理器（含桌面宿主）当前选中的文件路径</summary>
    private static List<string> TryGetExplorerSelection(IntPtr rootHwnd)
    {
        var result = new List<string>();
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null)
            {
                return result;
            }

            dynamic shell = Activator.CreateInstance(shellType)!;
            foreach (var window in shell.Windows())
            {
                dynamic w = window;
                try
                {
                    if ((IntPtr)w.HWND != rootHwnd)
                    {
                        continue;
                    }

                    foreach (var item in w.Document.SelectedItems())
                    {
                        dynamic it = item;
                        string path = it.Path;
                        if (!string.IsNullOrWhiteSpace(path))
                        {
                            result.Add(path);
                        }
                    }
                }
                catch
                {
                }
            }
        }
        catch
        {
        }

        return result;
    }

    private static string? GetProcessName(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch
        {
            return null;
        }
    }

    private static string ShortProcName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? "窗口" : name.Length > 12 ? name[..12] : name;

    /// <summary>屏幕点所在显示器的 DPI 倍率（150% → 1.5）。物理px / 倍率 = WPF DIP——
    /// 2.4.0 曾缺失此换算，150% 缩放下轮盘圆心按 1.5 倍偏出（用户实测'不跟手'）。</summary>
    private static double GetScaleAt(int x, int y)
    {
        try
        {
            var mon = MonitorFromPoint(new POINT { X = x, Y = y }, 2 /* MONITOR_DEFAULTTONEAREST */);
            if (mon != IntPtr.Zero && GetDpiForMonitor(mon, 0 /* MDT_EFFECTIVE_DPI */, out var dpiX, out _) == 0 && dpiX > 0)
            {
                return dpiX / 96.0;
            }
        }
        catch
        {
        }

        return 1.0;
    }

    // ── Win32（全部只读状态/查询，零钩子）──
    // 注意：POINT 传参类 API（GetCursorPos/WindowFromPoint/MonitorFromPoint）签名必须是
    // POINT 结构体——曾误写 (int,int)/out int,int，X 碰巧对、Y 丢失 = 命中/位置全错
    // （2.4.1/2.6.0 三案同根，均已修正）
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT pt);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT pt);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, int flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr hMonitor, int type, out uint dpiX, out uint dpiY);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }
}
