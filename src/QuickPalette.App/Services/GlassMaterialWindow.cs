namespace QuickPalette.App.Services;

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

/// <summary>
/// 玻璃材质窗（Win11 原生路线）：非分层原生窗 + DWMWA_SYSTEMBACKDROP_TYPE=ACRYLIC(3)
/// + DWMWA_WINDOW_CORNER_PREFERENCE=ROUND(2)——DWM 原生圆角亚克力（系统对话框同款材质），
/// 圆角由 DWM 自裁，天生没有 accent tint 矩形的直角残块问题。
/// 色调层不在本窗（本窗只有 DWM 材质），由主窗的圆角 BgGlass 罩提供（WPF 圆角=完美裁剪）。
///
/// 实证路线（2026-11-28）：
/// - accent tint=矩形，SetWindowRgn 裁不动（Rgn result=1 实测仍直角）→ 弃；
/// - Composition HostBackdropBrush 在此窗口形态采样为空（材质压黑）→ 弃；
/// - DWM 原生 backdrop + 系统圆角 = 稳定出材且圆角原生 ✓ 采此。
///
/// 跟随主窗、垫在主窗正下方、永不激活、Win11 专用（Win10 产品规则=纯色）。
/// </summary>
public sealed class GlassMaterialWindow : IDisposable
{
    private readonly Window _target;
    private readonly IntPtr _hwnd;
    private bool _syncing;
    private bool _disposed;

    public GlassMaterialWindow(Window target)
    {
        _target = target;

        var wc = new WndClass
        {
            Size = (uint)Marshal.SizeOf<WndClass>(),
            WndProc = DefWindowProc,
            HInstance = GetModuleHandleW(null),
            ClassName = "QuickPaletteGlassMaterial",
        };
        RegisterClassExW(ref wc);

        // 原生窗：NOACTIVATE|NOREDIRECTIONBITMAP|TOOLWINDOW——
        // NOREDIRECTIONBITMAP 是关键（WinUI/岛窗同款）：GDI 重定向位图会盖住 DWM 材质（实测回退灰）
        _hwnd = CreateWindowExW(0x08000000 | 0x00200000 | 0x80, wc.ClassName, "玻璃材质", 0x80000000,
            0, 0, 100, 100, IntPtr.Zero, IntPtr.Zero, wc.HInstance, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            throw new InvalidOperationException("glass material window creation failed");
        }

        // 关键：DWM 帧延伸进客户区（-1 全幅）——系统 backdrop 不做这步就是回退灰（实测）
        var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        DwmExtendFrameIntoClientArea(_hwnd, ref margins);

        // 系统圆角（DWM 自裁圆角=天生无直角）+ ACRYLIC 材质（回退 MAINWINDOW/Mica）
        var corner = 2; // DWMWCP_ROUND
        var hrCorner = DwmSetWindowAttribute(_hwnd, 33, ref corner, sizeof(int));
        var backdrop = 3; // DWMSBT_TRANSIENTWINDOW（亚克力）
        var hr3 = DwmSetWindowAttribute(_hwnd, 38, ref backdrop, sizeof(int));
        backdrop = 2;
        var hr2 = DwmSetWindowAttribute(_hwnd, 38, ref backdrop, sizeof(int));
        backdrop = 4;
        var hr4 = DwmSetWindowAttribute(_hwnd, 38, ref backdrop, sizeof(int));
        Serilog.Log.Information("GMW: DWM hr corner={C} acrylic3={A3} mica2={A2} tabbed4={A4}", hrCorner, hr3, hr2, hr4);

        Serilog.Log.Information("GMW: native material window created (backdrop=ACRYLIC/ROUND)");

        target.LocationChanged += (_, _) => Sync();
        target.SizeChanged += (_, _) => Sync();
        target.StateChanged += (_, _) => Sync();
        target.IsVisibleChanged += (_, _) => Sync();
        target.Closed += (_, _) =>
        {
            try
            {
                Dispose();
            }
            catch
            {
            }
        };

        Sync();
    }

    /// <summary>同步位置/尺寸/层序到目标窗（垫在目标窗正下方）</summary>
    public void Sync()
    {
        if (_syncing || _disposed)
        {
            return;
        }

        try
        {
            _syncing = true;
            var targetHwnd = new WindowInteropHelper(_target).Handle;
            if (targetHwnd == IntPtr.Zero)
            {
                return;
            }

            var visible = _target.IsVisible;
            ShowWindow(_hwnd, visible ? 8 : 0); // SW_SHOWNA / SW_HIDE

            GetWindowRect(targetHwnd, out var r);
            var w = r.Right - r.Left;
            var h = r.Bottom - r.Top;
            if (w <= 0 || h <= 0)
            {
                return;
            }

            SetWindowPos(_hwnd, targetHwnd, r.Left, r.Top, w, h, 0x0010 | 0x0004); // NOACTIVATE|NOZORDER
            SetWindowPos(_hwnd, targetHwnd, 0, 0, 0, 0, 0x0010 | 0x0002 | 0x0001 | 0x0400); // 垫在主窗正下方
        }
        catch
        {
        }
        finally
        {
            _syncing = false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_hwnd != IntPtr.Zero)
        {
            DestroyWindow(_hwnd);
        }
    }

    // ── Win32 ──
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClass
    {
        public uint Size;
        public uint Style;
        public WndProcDelegate WndProc;
        public int ClsExtra;
        public int WndExtra;
        public IntPtr HInstance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public string MenuName;
        public string ClassName;
        public IntPtr SmallIcon;
    }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WndClass wc);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string className, string title, uint style,
        int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr data);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private static IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        => DefWindowProcW(hWnd, msg, wParam, lParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int cmd);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT r);

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref Margins margins);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hWnd, int attr, ref int value, int size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? name);
}
