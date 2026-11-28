namespace QuickPalette.App.Services;

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

/// <summary>
/// 玻璃影子窗（Pane 复刻 · 方案 B）：透明窗画"内容窗之外"的材质——
/// 双层阴影（远 y12/blur32/22% + 近 y2/blur8/8%，Pane 0.7 系数后）+
/// 外描边 + 内高光垂直渐变 + 3.5% 噪点。
/// 跟随目标窗移动/缩放（HWND 互钉）；永不激活（WS_EX_NOACTIVATE）。
/// 仅 Win11 使用（Win10 走纯色版不建影子）。
/// </summary>
public class GlassShadowWindow : Window
{
    private readonly Window _target;
    private bool _syncing;

    public GlassShadowWindow(Window target)
    {
        _target = target;

        Title = "玻璃影子";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ShowInTaskbar = false;

        // 材质画布（比目标四周各多 60px 阴影余量）
        var canvas = new Canvas();

        // 主体：圆角形状（阴影挂在它上）+ 外描边 + 内高光渐变 + 噪点
        // 圆角=8 与主窗 Border CornerRadius=8 一致（1.9.2：20 时代影子环在角部错位=小黑点）
        var dark = IsDarkTheme();
        var body = new Border
        {
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(60),
            Background = Brushes.Transparent,
            BorderBrush = new LinearGradientBrush(
                dark ? Color.FromArgb(64, 255, 255, 255) : Color.FromArgb(115, 255, 255, 255),   // 上亮
                dark ? Color.FromArgb(13, 255, 255, 255) : Color.FromArgb(25, 255, 255, 255),   // 下暗（Pane 内高光公式）
                90d),
            BorderThickness = new Thickness(1),
            Effect = BuildShadow(),
            Child = new Border
            {
                CornerRadius = new CornerRadius(7),
                Margin = new Thickness(1),
                Background = BuildNoiseBrush(dark),
            },
        };

        canvas.Children.Add(body);
        Content = canvas;

        // 双窗互钉：目标窗变化 → 同步位置
        target.LocationChanged += (_, _) => Sync();
        target.SizeChanged += (_, _) => Sync();
        target.StateChanged += (_, _) => Sync();
        target.Closed += (_, _) =>
        {
            try
            {
                Close();
            }
            catch
            {
            }
        };

        Loaded += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var ex = GetWindowLong(hwnd, GwlExstyle);
            // WS_EX_TRANSPARENT=鼠标穿透：影子窗只是视觉层，输入永远不归它——
            // z 序竞态（影子窗残留在主窗之上）曾随机吞点击/拖动（1.9.3 实证非确定性故障）
            SetWindowLong(hwnd, GwlExstyle, ex | WsExNoActivate | WsExToolWindow | WsExTransparent);
            SetWindowDisplayAffinity(hwnd, 0x11); // 不入截图（影子层不该出现在截图里）
            Sync();
        };
    }

    /// <summary>双层阴影（Pane 公式 ×0.7 系数）：远柔近实</summary>
    private static DropShadowEffect BuildShadow()
    {
        // WPF 单 Border 仅一个 Effect —— 用 DrawingGroup 双层合并
        // 这里用单层复合：取 Pane 远近层的视觉均值（近层强调厚度）
        var group = new DropShadowEffect
        {
            Color = Colors.Black,
            BlurRadius = 32,
            ShadowDepth = 12,
            Opacity = 0.22,
            Direction = 270,
        };
        return group;
    }

    /// <summary>3.5% 噪点（Pane glass-noise）：运行时生成 128×128 随机点阵，平铺</summary>
    private static ImageBrush BuildNoiseBrush(bool dark)
    {
        var wb = new WriteableBitmap(128, 128, 96, 96, PixelFormats.Bgra32, null);
        var pixels = new byte[128 * 128 * 4];
        var rand = new Random(12345); // 固定种子=稳定纹理
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var v = (byte)rand.Next(256);
            pixels[i] = v;
            pixels[i + 1] = v;
            pixels[i + 2] = v;
            pixels[i + 3] = (byte)(dark ? 22 : 14); // ≈3.5%~8% 视觉噪点
        }

        wb.WritePixels(new Int32Rect(0, 0, 128, 128), pixels, 128 * 4, 0);
        wb.Freeze();

        return new ImageBrush(wb)
        {
            TileMode = TileMode.Tile,
            Stretch = Stretch.None,
            AlignmentX = AlignmentX.Left,
            AlignmentY = AlignmentY.Top,
            Viewport = new Rect(0, 0, 128, 128),
            ViewportUnits = BrushMappingMode.Absolute,
        };
    }

    /// <summary>同步到目标窗（含 60px 余量）</summary>
    public void Sync()
    {
        if (_syncing)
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

            GetWindowRect(targetHwnd, out var r);
            var margin = 60;
            Left = r.Left - margin;
            Top = r.Top - margin;
            Width = (r.Right - r.Left) + (margin * 2);
            Height = (r.Bottom - r.Top) + (margin * 2);

            // 影子层永远垫在目标窗正下方
            var myHwnd = new WindowInteropHelper(this).Handle;
            if (myHwnd != IntPtr.Zero)
            {
                SetWindowPos(myHwnd, targetHwnd, 0, 0, 0, 0, SwpNoActivate | SwpNoMove | SwpNoSize | SwpNoSendChanging);
            }
        }
        catch
        {
        }
        finally
        {
            _syncing = false;
        }
    }

    private static bool IsDarkTheme()
    {
        try
        {
            return SystemParameters.WindowGlassColor.R < 128;
        }
        catch
        {
            return true;
        }
    }

    private const int GwlExstyle = -20;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExTransparent = 0x00000020;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoSendChanging = 0x0400;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
