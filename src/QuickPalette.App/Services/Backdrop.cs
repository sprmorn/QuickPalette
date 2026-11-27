namespace QuickPalette.App.Services;

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

/// <summary>
/// 磨砂玻璃背景（Pane 复刻）。
/// 关键实证（日志+用户规律）：DwmSetWindowAttribute 返回 true 但视觉"纯色"——
/// DWM 合成时机问题：窗口 Show 瞬间设置会被 pending，需合成完成后重设才显形
/// （用户'切主题后才变'正是切主题触发了 DWM 重合成）。
/// 对策：①多时机三连刷新 ②Mica(2) 优先回退 Acrylic(3) ③禁 DWM 自动圆角（消角部白点）。
/// Win10：不加磨砂（产品规则：纯色版）。
/// </summary>
public static class Backdrop
{
    private static readonly ConcurrentDictionary<IntPtr, byte> Armed = new();

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled",
        typeof(bool),
        typeof(Backdrop),
        new PropertyMetadata(false, OnIsEnabledChanged));

    public static void SetIsEnabled(DependencyObject element, bool value)
        => element.SetValue(IsEnabledProperty, value);

    public static bool GetIsEnabled(DependencyObject element)
        => (bool)element.GetValue(IsEnabledProperty);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Window window || e.NewValue is not true)
        {
            return;
        }

        if (window.IsLoaded)
        {
            Apply(window);
        }
        else
        {
            window.SourceInitialized += (_, _) => Apply(window);
        }
    }

    /// <summary>对窗口开启磨砂（幂等）。含三连刷新（100/500/1200ms）抗 DWM 合成时序。</summary>
    public static void Apply(Window window)
    {
        try
        {
            if (Environment.OSVersion.Version.Build < 22000)
            {
                return; // Win10 = 纯色版
            }

            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            // 禁 DWM 自动圆角（自绘负责）
            var noRound = 1; // DWMWCP_DO_NOT_ROUND
            DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref noRound, sizeof(int));

            // GDI 窗口区域圆角裁剪（Pane 同款 CreateRoundRectRgn）：
            // accent 的 tint/blur 画在窗口矩形上——不裁区域=角部主题色直角块！
            ApplyRoundRegion(window, hwnd);

            var ok = SetBackdrop(hwnd);
            Serilog.Log.Information("Backdrop applied to {Win}: {Ok}", window.Title, ok);

            // 三连刷新：DWM 合成完成后再设一次（Show 瞬间会被 pending='纯色'的根因）
            if (Armed.TryAdd(hwnd, 0))
            {
                var t = new DispatcherTimer();
                var ticks = 0;
                t.Interval = TimeSpan.FromMilliseconds(350);
                t.Tick += (_, _) =>
                {
                    ticks++;
                    try
                    {
                        if (!window.IsLoaded || new WindowInteropHelper(window).Handle == IntPtr.Zero)
                        {
                            t.Stop();
                            return;
                        }

                        SetBackdrop(new WindowInteropHelper(window).Handle);
                        window.InvalidateVisual();
                        if (ticks >= 4)
                        {
                            t.Stop();
                        }
                    }
                    catch
                    {
                        t.Stop();
                    }
                };
                t.Start();
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Acrylic backdrop apply failed");
        }
    }

    /// <summary>accent（SetWindowCompositionAttribute AcrylicBlurBehind）——
    /// 实证链：accent 必须配透明窗（普通窗上被忽略）；透明窗+黑色 tint=黑边，
    /// tint 改主题色（GradientColor=ABGR 半透明）=黑边消失、blur+tint 一体。
    /// </summary>
    private static bool SetBackdrop(IntPtr hwnd)
    {
        // tint 取当前主题色（BGRA→ABGR），深浅自适应
        var tint = GetTintAbgr();

        var accent = new AccentPolicy
        {
            AccentState = AccentEnableAcrylicBlurBehind,
            AccentFlags = 2,
            GradientColor = tint,
            AnimationId = 0,
        };

        var data = new WindowCompositionAttributeData
        {
            Attribute = WcaAccentPolicy,
            SizeOfData = Marshal.SizeOf(accent),
            Data = Marshal.AllocHGlobal(Marshal.SizeOf(accent)),
        };

        var ok = false;
        try
        {
            Marshal.StructureToPtr(accent, data.Data, false);
            ok = SetWindowCompositionAttribute(hwnd, ref data) == 0;
        }
        finally
        {
            Marshal.FreeHGlobal(data.Data);
        }

        return ok;
    }

    /// <summary>GDI 圆角区域（Pane 同款）：窗口尺寸变化自动重设</summary>
    private static void ApplyRoundRegion(Window window, IntPtr hwnd)
    {
        void Set()
        {
            try
            {
                var w = (int)(window.ActualWidth * GetDpiScale(window));
                var h = (int)(window.ActualHeight * GetDpiScale(window));
                if (w <= 0 || h <= 0)
                {
                    return;
                }

                var radius = (int)(20 * GetDpiScale(window)) * 2; // 与 Border CornerRadius=20 一致
                var rgn = CreateRoundRectRgn(0, 0, w + 1, h + 1, radius, radius);
                SetWindowRgn(hwnd, rgn, true);
            }
            catch
            {
            }
        }

        Set();
        window.SizeChanged += (_, _) => Set();
    }

    private static double GetDpiScale(Window window)
    {
        try
        {
            var src = PresentationSource.FromVisual(window);
            return src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        }
        catch
        {
            return 1.0;
        }
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect, int nWidthEllipse, int nHeightEllipse);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);
    private static uint GetTintAbgr()
    {
        try
        {
            if (System.Windows.Application.Current?.Resources["BgWindow"] is System.Windows.Media.SolidColorBrush b)
            {
                var c = b.Color; // 主题窗色 RGB
                const byte alpha = 100; // ≈39%（Pane 通透感）
                return (uint)((alpha << 24) | (c.B << 16) | (c.G << 8) | c.R);
            }
        }
        catch
        {
        }

        return 0x6446342B; // 深色默认
    }

    private const int AccentEnableAcrylicBlurBehind = 4;
    private const int WcaAccentPolicy = 19;

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    private const int DwmwaSystemBackdropType = 38;
    private const int DwmwaWindowCornerPreference = 33;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
