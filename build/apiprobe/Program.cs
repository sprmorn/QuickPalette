// 暂存坞 E2E 验证器：启动真实 QuickPalette.App，验证三态——
// T1 启动 2.5s 内永不现形（零闪）  T2 拖窗口全程不现形  T3 真文件拖悬至坞上才现形  T4 真文本拖同样现形
// 判定=窗口状态直读（IsWindowVisible + layered alpha）+ 像素截图为视觉铁证。
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

class DockE2E
{
    static StreamWriter _log;
    static IntPtr _dockHwnd;
    static IntPtr _srcHwnd;
    static Window _src;
    static System.Windows.Point _pressAt;
    static bool _pressDown;
    static string _dragMode = "file";
    static string _dragFile;
    static readonly string _outDir = @"D:\Desktop\轻启\.session-logs-prev";

    static void L(string msg)
    {
        var line = $"[{DateTime.Now:HH:mm:ss.fff}] {msg}";
        _log.WriteLine(line);
        _log.Flush();
        Console.WriteLine(line);
    }

    [STAThread]
    static void Main()
    {
        _log = new StreamWriter(Path.Combine(Path.GetTempPath(), "qp_dock_e2e.log"), false, new UTF8Encoding(false));
        SetProcessDpiAwarenessContext(new IntPtr(-4));

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += (_, _) =>
        {
            _src = new Window
            {
                Title = "DockE2ESource",
                Width = 360,
                Height = 130,
                Left = 200,
                Top = 120,
                Content = new TextBlock { Text = "E2E 拖源窗", FontSize = 14, Margin = new Thickness(16) },
            };
            _src.MouseLeftButtonDown += (_, e) => { _pressDown = true; _pressAt = e.GetPosition(_src); _src.CaptureMouse(); };
            _src.MouseMove += (_, e) =>
            {
                if (!_pressDown) return;
                var p = e.GetPosition(_src);
                if (Math.Abs(p.X - _pressAt.X) + Math.Abs(p.Y - _pressAt.Y) < 12) return;
                _pressDown = false;
                _src.ReleaseMouseCapture();
                var data = _dragMode == "file"
                    ? new DataObject(DataFormats.FileDrop, new[] { _dragFile })
                    : new DataObject(DataFormats.UnicodeText, "E2E 文本拖动内容");
                L($"  DoDragDrop 开始 mode={_dragMode}");
                var eff = DragDrop.DoDragDrop(_src, data, DragDropEffects.Copy | DragDropEffects.Move);
                L($"  DoDragDrop 结束 result={eff}");
            };
            _src.MouseLeftButtonUp += (_, _) => { _pressDown = false; _src.ReleaseMouseCapture(); };
            _src.SourceInitialized += (_, _) => _srcHwnd = new WindowInteropHelper(_src).Handle;
            _src.Show();

            Task.Run(() => Run(app));
        };
        app.Run();
    }

    static void Run(Application app)
    {
        try
        {
            _dragFile = Path.Combine(Path.GetTempPath(), "qp-e2e-src.txt");
            File.WriteAllText(_dragFile, "e2e drag source");

            // ── T0：启动真实 App ──
            var exe = @"D:\Desktop\轻启\src\QuickPalette.App\bin\Debug\net9.0-windows10.0.22621.0\QuickPalette.App.exe";
            L("T0 启动 QuickPalette.App…");
            var proc = Process.Start(exe);
            var deadline = DateTime.Now.AddSeconds(15);
            while (_dockHwnd == IntPtr.Zero && DateTime.Now < deadline)
            {
                _dockHwnd = FindWindowByTitle("暂存坞");
                Task.Delay(100).Wait();
            }

            if (_dockHwnd == IntPtr.Zero)
            {
                L("✗ 找不到暂存坞窗口（检查设置里暂存坞是否启用）");
                return;
            }

            L($"T0 暂存坞 hwnd=0x{_dockHwnd.ToInt64():X}");
            GetWindowRect(_dockHwnd, out var dr);
            var dockCx = (dr.Left + dr.Right) / 2;
            var dockCy = (dr.Top + dr.Bottom) / 2;

            // ── T1：启动零闪（2.5s 高频监视） ──
            L("T1 启动零闪监视 2.5s…");
            var t1Fail = 0;
            for (var i = 0; i < 25; i++)
            {
                if (IsTrulyVisible(_dockHwnd))
                {
                    t1Fail++;
                    L($"  ⚠ T1 t={i * 100}ms 坞可见（闪现！）");
                }

                Task.Delay(100).Wait();
            }

            Shot("t1-startup-monitor.png", dr);
            L($"T1 结论：25 采样中可见次数={t1Fail} → {(t1Fail == 0 ? "✓ 零闪" : "✗ 有闪")}");

            // ── T2：拖窗口横穿坞区，全程不现形 ──
            L("T2 拖窗口横穿坞区…");
            if (GetWindowRect(_srcHwnd, out var sr))
            {
                var x0 = (sr.Left + sr.Right) / 2;
                var y0 = (sr.Top + sr.Bottom) / 2;
                SetCursorPos(x0, y0);
                Task.Delay(200).Wait();
                mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
                Task.Delay(120).Wait();
                var t2Fail = 0;
                for (var i = 1; i <= 14; i++)
                {
                    RealMove(x0 + (dockCx - x0) * i / 14, y0 + (dockCy - y0) * i / 14);
                    Task.Delay(80).Wait();
                    if (IsTrulyVisible(_dockHwnd))
                    {
                        t2Fail++;
                    }
                }

                RealMove(dockCx, dockCy);
                Task.Delay(300).Wait();
                if (IsTrulyVisible(_dockHwnd))
                {
                    t2Fail++;
                }

                Shot("t2-window-drag.png", dr);
                mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
                Task.Delay(400).Wait();
                L($"T2 结论：拖窗口全程可见次数={t2Fail} → {(t2Fail == 0 ? "✓ 不现形" : "✗ 误现形")}");
            }

            Task.Delay(800).Wait();

            // ── T3：真文件拖悬至坞上 → 必须现形 ──
            L("T3 真文件拖 → 悬停坞上…");
            var shown3 = DragToDockAndCheck("file", "t3-file-drag.png");
            L($"T3 结论：悬停坞上可见={shown3} → {(shown3 ? "✓ 真拖现形" : "✗ 未现形")}");
            Task.Delay(1500).Wait();
            var hiddenAfter = !IsTrulyVisible(_dockHwnd);
            L($"T3b 取消拖动后收起={hiddenAfter} → {(hiddenAfter ? "✓" : "✗")}");

            // ── T4：真文本拖悬至坞上 → 必须现形 ──
            L("T4 真文本拖 → 悬停坞上…");
            var shown4 = DragToDockAndCheck("text", "t4-text-drag.png");
            L($"T4 结论：悬停坞上可见={shown4} → {(shown4 ? "✓ 真拖现形" : "✗ 未现形")}");

            try { File.Delete(_dragFile); } catch { }
            L("════ E2E 完成 ════");
        }
        catch (Exception ex)
        {
            L("异常: " + ex);
        }
        finally
        {
            app.Dispatcher.Invoke(() => app.Shutdown());
        }
    }

    static bool DragToDockAndCheck(string mode, string shotName)
    {
        appDispatcherActivate();
        Task.Delay(300).Wait();
        GetWindowRect(_dockHwnd, out var dr);
        var dockCx = (dr.Left + dr.Right) / 2;
        var dockCy = (dr.Top + dr.Bottom) / 2;
        GetWindowRect(_srcHwnd, out var sr);
        var x0 = (sr.Left + sr.Right) / 2;
        var y0 = (sr.Top + sr.Bottom) / 2;

        _dragMode = mode;
        SetCursorPos(x0, y0);
        Task.Delay(200).Wait();
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
        Task.Delay(120).Wait();
        for (var i = 1; i <= 4; i++)
        {
            RealMove(x0 + i * 8, y0 + i * 6);
            Task.Delay(80).Wait();
        }

        Task.Delay(500).Wait();
        // 途中采样：未到坞前应不可见
        var preVisible = IsTrulyVisible(_dockHwnd);
        L($"  途中（未悬停坞）可见={preVisible}（期望 False）");
        for (var i = 1; i <= 12; i++)
        {
            RealMove(x0 + 32 + (dockCx - x0 - 32) * i / 12, y0 + 24 + (dockCy - y0 - 24) * i / 12);
            Task.Delay(70).Wait();
        }

        RealMove(dockCx, dockCy);
        // 悬停期逐拍采样：坞可见态 + 光标下真实命中窗口
        var shown = false;
        for (var t = 0; t < 8; t++)
        {
            Task.Delay(100).Wait();
            var vis = IsTrulyVisible(_dockHwnd);
            var hit = WindowFromPoint(new POINT { X = dockCx, Y = dockCy });
            var cls = new System.Text.StringBuilder(256);
            GetClassName(hit, cls, 256);
            var styleVisible = (GetWindowLong(_dockHwnd, -16) & 0x10000000) != 0;
            L($"  采样 t={t * 100}ms 可见={vis} WS_VISIBLE={styleVisible} 命中=0x{hit.ToInt64():X}/{cls}");
            if (vis)
            {
                shown = true;
            }
        }

        Shot(shotName, dr);
        SendKey(0x1B, true);
        Task.Delay(400).Wait();
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
        Task.Delay(600).Wait();
        return shown;
    }

    static void appDispatcherActivate()
    {
        try
        {
            _src.Dispatcher.Invoke(() => _src.Activate());
        }
        catch
        {
        }
    }

    /// <summary>真可见 = WS_VISIBLE 且（非 layered 或 alpha>0）</summary>
    static bool IsTrulyVisible(IntPtr h)
    {
        if (!IsWindowVisible(h))
        {
            return false;
        }

        var ex = GetWindowLong(h, -20);
        if ((ex & 0x80000) == 0) // 非 layered → 不透明可见
        {
            return true;
        }

        byte alpha;
        int flags;
        if (!GetLayeredWindowAttributes(h, out _, out alpha, out flags))
        {
            return true;
        }

        return (flags & 0x2) == 0 || alpha > 0; // LWA_ALPHA 且 alpha=0 → 不可见
    }

    static void Shot(string name, RECT region)
    {
        try
        {
            var w = region.Right - region.Left;
            var h = region.Bottom - region.Top;
            using var bmp = new Bitmap(w, h);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(region.Left, region.Top, 0, 0, new System.Drawing.Size(w, h));
            }

            bmp.Save(Path.Combine(_outDir, name), ImageFormat.Png);
            L($"  截图保存 {name}");
        }
        catch (Exception ex)
        {
            L("  截图失败: " + ex.Message);
        }
    }

    static IntPtr FindWindowByTitle(string title)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            var sb = new System.Text.StringBuilder(512);
            GetWindowText(h, sb, 512);
            if (sb.ToString() == title) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    // ── Win32 ──
    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X, Y; }

    delegate bool EnumWindowsProc(IntPtr h, IntPtr l);

    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int idx);
    [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr h, out int key, out byte alpha, out int flags);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    // ── 真输入移动：SetCursorPos 不产生输入队列事件（LL 钩子收不到！），拖动必须用 mouse_event 注入 ──
    static void RealMove(int x, int y)
    {
        var vsX = GetSystemMetrics(76); // SM_XVIRTUALSCREEN
        var vsY = GetSystemMetrics(77);
        var vsW = GetSystemMetrics(78);
        var vsH = GetSystemMetrics(79);
        var nx = (int)((x - vsX) * 65535.0 / Math.Max(1, vsW - 1));
        var ny = (int)((y - vsY) * 65535.0 / Math.Max(1, vsH - 1));
        mouse_event(0x8001, (uint)nx, (uint)ny, 0, UIntPtr.Zero); // MOVE|ABSOLUTE
    }

    static void RealMoveTo(int x, int y, int steps, int delayMs)
    {
        GetCursorPos(out var cur);
        for (var i = 1; i <= steps; i++)
        {
            RealMove(cur.X + (x - cur.X) * i / steps, cur.Y + (y - cur.Y) * i / steps);
            Task.Delay(delayMs).Wait();
        }
    }

    static void SendKey(byte vk, bool up) => keybd_event(vk, 0, up ? 0x0002u : 0u, UIntPtr.Zero);

    [DllImport("user32.dll")] static extern int GetSystemMetrics(int idx);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
}
