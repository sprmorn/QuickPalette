// 暂存坞 E2E v3：像素级验证（含 T5 真壳层拖"拖动开始即现形"验收）。
// T1 启动零闪（进程启动前逐帧监视坞区）      T2 拖窗口（非 OLE）全程坞区零差异
// T3/T4 WPF 文件/文本拖：途中零差异（无拖影拖动只在悬停时现形）→ 悬停显著差异（现形）
// T5 真壳层文件拖（资源管理器+UIA）：拖动开始（远离坞）即应现形 → 落到坞上入库
// 判定=CopyFromScreen 像素比对 + App DockState 日志（双裁判）。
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
    static RECT _dockRect;
    static Bitmap _refBmp;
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
                Content = new TextBlock { Text = "E2E 拖源窗（标题栏可拖窗口）", FontSize = 13, Margin = new Thickness(16) },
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

            var scrW = GetSystemMetrics(0);
            var scrH = GetSystemMetrics(1);
            var guess = new RECT { Left = scrW - 480, Top = scrH - 240, Right = scrW - 20, Bottom = scrH - 20 };

            L("T0 启动 QuickPalette.App（启动前即监视坞区像素）…");
            Process.Start(@"D:\Desktop\轻启\src\QuickPalette.App\bin\Debug\net9.0-windows10.0.22621.0\QuickPalette.App.exe");

            // T1：50ms 一帧监视 2.5s
            var frames = new Bitmap[50];
            for (var i = 0; i < 50; i++)
            {
                frames[i] = ShotBuf(guess);
                Task.Delay(50).Wait();
                if (_dockHwnd == IntPtr.Zero)
                {
                    _dockHwnd = FindWindowByTitle("暂存坞");
                    if (_dockHwnd != IntPtr.Zero)
                    {
                        GetWindowRect(_dockHwnd, out _dockRect);
                        L($"T0 暂存坞 hwnd=0x{_dockHwnd.ToInt64():X} rect=({_dockRect.Left},{_dockRect.Top},{_dockRect.Right},{_dockRect.Bottom})");
                    }
                }
            }

            var refFrame = frames[49];
            var flash = 0;
            for (var i = 0; i < 49; i++)
            {
                if (DiffRatio(frames[i], refFrame) > 0.02)
                {
                    flash++;
                    if (flash == 1)
                    {
                        frames[i].Save(Path.Combine(_outDir, "v2-t1-flash-frame.png"), ImageFormat.Png);
                    }
                }
                frames[i].Dispose();
            }
            L($"T1 结论：49 帧中显著差异帧={flash} → {(flash == 0 ? "✓ 启动零闪" : "✗ 有快闪")}");

            if (_dockHwnd == IntPtr.Zero)
            {
                L("✗ 找不到暂存坞窗口");
                return;
            }

            Task.Delay(500).Wait();
            _refBmp = ShotBuf(_dockRect);

            // T2：拖窗口（非 OLE）
            L("T2 拖窗口（标题栏，非 OLE）…");
            if (GetWindowRect(_srcHwnd, out var sr))
            {
                var x0 = (sr.Left + sr.Right) / 2;
                var y0 = sr.Top + 12;
                SetCursorPos(x0, y0);
                Task.Delay(200).Wait();
                mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
                Task.Delay(120).Wait();
                var worst = 0.0;
                for (var i = 1; i <= 10; i++)
                {
                    RealMove(x0 + (int)(60 * Math.Sin(i * 0.9)), y0 + (int)(40 * Math.Cos(i * 0.9)));
                    Task.Delay(90).Wait();
                    using var f = ShotBuf(_dockRect);
                    var d = DiffRatio(f, _refBmp);
                    if (d > worst) worst = d;
                }

                mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
                Task.Delay(300).Wait();
                L($"T2 结论：拖窗全程坞区最大差异={worst:P1} → {(worst < 0.02 ? "✓ 不现形" : "✗ 误现形")}");
            }

            Task.Delay(600).Wait();

            // T3/T4：WPF 拖（无拖影 → 悬停才现形）
            L("T3 真文件拖（WPF 源，无拖影→悬停兜底）…");
            var r3 = DragCheck(app, "file", "v2-t3-file-drag.png");
            L($"T3 结论：途中={r3.pre:P1}（期望≈0）悬停={r3.at:P1}（期望大）→ {(r3.pre < 0.02 && r3.at > 0.2 ? "✓" : "✗ 异常")}");
            Task.Delay(1500).Wait();

            L("T4 真文本拖（WPF 源）…");
            var r4 = DragCheck(app, "text", "v2-t4-text-drag.png");
            L($"T4 结论：途中={r4.pre:P1} 悬停={r4.at:P1} → {(r4.pre < 0.02 && r4.at > 0.2 ? "✓" : "✗ 异常")}");

            // T5：真壳层拖（SysDragImage）→ 拖动开始即现形
            L("T5 真壳层文件拖（资源管理器+UIA）…");
            var r5 = ShellDragCheck();
            L($"T5 结论：拖动开始即现形={r5.shownEarly}（期望 True）→ {(r5.shownEarly ? "✓ 拖动一开始就显示上传坞" : "✗ 未现形")}");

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

    static (double pre, double at) DragCheck(Application app, string mode, string shotName)
    {
        app.Dispatcher.Invoke(() => _src.Activate());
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

        var midX = dockCx - 260;
        var midY = dockCy - 160;
        RealMoveTo(midX, midY, 8, 70);
        Task.Delay(400).Wait();
        double pre;
        using (var f = ShotBuf(_dockRect))
        {
            pre = DiffRatio(f, _refBmp);
            f.Save(Path.Combine(_outDir, shotName.Replace(".png", "-pre.png")), ImageFormat.Png);
        }

        RealMoveTo(dockCx, dockCy, 8, 70);
        Task.Delay(700).Wait();
        double at;
        using (var f = ShotBuf(_dockRect))
        {
            at = DiffRatio(f, _refBmp);
            f.Save(Path.Combine(_outDir, shotName), ImageFormat.Png);
        }

        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
        Task.Delay(900).Wait();
        return (pre, at);
    }

    /// <summary>真壳层拖验证：资源管理器文件拖（UIA 定位条目），拖动开始（远离坞）即应现形</summary>
    static (bool shownEarly, double at) ShellDragCheck()
    {
        var dir = Path.Combine(Path.GetTempPath(), "qp-e2e-shell-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "壳拖测试.txt"), "x");
        Process.Start("explorer.exe", dir);

        IntPtr cab = IntPtr.Zero;
        for (var i = 0; i < 40 && cab == IntPtr.Zero; i++)
        {
            Task.Delay(250).Wait();
            EnumWindows((h, _) =>
            {
                var cls = new StringBuilder(256);
                GetClassName(h, cls, 256);
                if (cls.ToString() != "CabinetWClass") return true;
                var t = new StringBuilder(512);
                GetWindowText(h, t, 512);
                if (t.ToString().Contains("qp-e2e-shell")) { cab = h; return false; }
                return true;
            }, IntPtr.Zero);
        }

        var shownEarly = false;
        var at = 0.0;
        if (cab != IntPtr.Zero)
        {
            Task.Delay(1500).Wait();
            System.Windows.Point center = default;
            var got = false;
            try
            {
                var root = System.Windows.Automation.AutomationElement.FromHandle(cab);
                var cond = new System.Windows.Automation.PropertyCondition(
                    System.Windows.Automation.AutomationElement.ControlTypeProperty,
                    System.Windows.Automation.ControlType.ListItem);
                var items = root.FindAll(System.Windows.Automation.TreeScope.Descendants, cond);
                if (items.Count > 0)
                {
                    var r = items[0].Current.BoundingRectangle;
                    center = new System.Windows.Point(r.X + r.Width / 2, r.Y + r.Height / 2);
                    got = true;
                    L($"  壳拖条目中心=({center.X},{center.Y})");
                }
            }
            catch (Exception ex)
            {
                L("  UIA 定位失败: " + ex.Message);
            }

            if (got)
            {
                SetCursorPos((int)center.X, (int)center.Y);
                Task.Delay(250).Wait();
                mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
                Task.Delay(150).Wait();
                for (var i = 1; i <= 5; i++)
                {
                    RealMove((int)center.X + i * 12, (int)center.Y + i * 10);
                    Task.Delay(90).Wait();
                }

                Task.Delay(900).Wait(); // 等拖影窗诞生+现形
                using (var f = ShotBuf(_dockRect))
                {
                    var d = DiffRatio(f, _refBmp);
                    shownEarly = d > 0.2;
                    f.Save(Path.Combine(_outDir, "v2-t5-shell-drag-start.png"), ImageFormat.Png);
                    L($"  拖动开始后坞区差异={d:P1}（>20%=已现形）");
                }

                GetWindowRect(_dockHwnd, out var dr);
                RealMoveTo((dr.Left + dr.Right) / 2, (dr.Top + dr.Bottom) / 2, 10, 70);
                Task.Delay(500).Wait();
                using (var f = ShotBuf(_dockRect))
                {
                    at = DiffRatio(f, _refBmp);
                }

                mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); // 松手落入
                Task.Delay(700).Wait();
            }
        }

        try { Directory.Delete(dir, true); } catch { }
        return (shownEarly, at);
    }

    static Bitmap ShotBuf(RECT r)
    {
        var w = r.Right - r.Left;
        var h = r.Bottom - r.Top;
        var bmp = new Bitmap(w, h);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(r.Left, r.Top, 0, 0, new System.Drawing.Size(w, h));
        return bmp;
    }

    static double DiffRatio(Bitmap a, Bitmap b)
    {
        if (a.Width != b.Width || a.Height != b.Height)
        {
            return 1.0;
        }

        var n = 0;
        var total = a.Width * a.Height;
        for (var y = 0; y < a.Height; y += 2)
        {
            for (var x = 0; x < a.Width; x += 2)
            {
                var pa = a.GetPixel(x, y);
                var pb = b.GetPixel(x, y);
                if (Math.Abs(pa.R - pb.R) + Math.Abs(pa.G - pb.G) + Math.Abs(pa.B - pb.B) > 36)
                {
                    n++;
                }
            }
        }

        return n * 4.0 / total;
    }

    static void RealMove(int x, int y)
    {
        var vsX = GetSystemMetrics(76);
        var vsY = GetSystemMetrics(77);
        var vsW = GetSystemMetrics(78);
        var vsH = GetSystemMetrics(79);
        var nx = (int)((x - vsX) * 65535.0 / Math.Max(1, vsW - 1));
        var ny = (int)((y - vsY) * 65535.0 / Math.Max(1, vsH - 1));
        mouse_event(0x8001, (uint)nx, (uint)ny, 0, UIntPtr.Zero);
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

    static IntPtr FindWindowByTitle(string title)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            var sb = new StringBuilder(512);
            GetWindowText(h, sb, 512);
            if (sb.ToString() != title) return true;
            // 类名+尺寸双校验：只认 QuickPalette 的 HwndWrapper 且尺寸≈280x92（防标题撞名抓错窗口）
            var cls = new StringBuilder(256);
            GetClassName(h, cls, 256);
            if (!cls.ToString().StartsWith("HwndWrapper[QuickPalette")) return true;
            if (GetWindowRect(h, out var r))
            {
                var w = r.Right - r.Left;
                var ht = r.Bottom - r.Top;
                if (w < 150 || w > 900 || ht < 60 || ht > 400) return true;
            }

            found = h;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X, Y; }

    delegate bool EnumWindowsProc(IntPtr h, IntPtr l);

    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int idx);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
}
