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

    /// <summary>对窗口开启磨砂（幂等）。
    /// 普通窗：DWM 原生 backdrop + DWM 自动圆角（DWMWCP_ROUND=系统圆角，不可能直角）；
    /// 透明窗（小窗）：accent。Win10：纯色。</summary>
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

            if (!window.AllowsTransparency)
            {
                // 普通窗（WPF-UI 成熟配方）：DWM 圆角（已实证 80% 桌面=真圆角）
                // + accent 纯 blur（GlassFrameThickness=-1 全玻璃区下渲染——0 时不渲染的旧坑）
                var corner = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int));
                SetAccent(hwnd);
                SetDwmBackdrop(hwnd); // 双管：某些系统组合下 DWM 版补渲染
                Serilog.Log.Information("Backdrop hybrid applied to {Win}", window.Title);
            }
            else
            {
                // 透明窗：accent 纯 blur（tint=0）+ Rgn 裁 blur 矩形=真圆角
                // （tint 不受 Rgn 裁=之前直角根因；纯 blur 受 Rgn 裁 ✓）
                ApplyRoundRegion(window, hwnd);
                SetAccent(hwnd);
                Serilog.Log.Information("Backdrop accent applied to {Win}", window.Title);
            }

            // 三连刷新：DWM 合成完成后再设一次（Show 瞬间会被 pending）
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

                        var h = new WindowInteropHelper(window).Handle;
                        if (!window.AllowsTransparency)
                        {
                            SetDwmBackdrop(h);
                        }
                        else
                        {
                            SetAccent(h);
                        }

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

    /// <summary>DWM backdrop：TRANSIENTWINDOW（Acrylic）→ Mica 回退</summary>
    private static bool SetDwmBackdrop(IntPtr hwnd)
    {
        var v = 3; // DWMSBT_TRANSIENTWINDOW
        if (DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref v, sizeof(int)) == 0)
        {
            return true;
        }

        v = 2; // DWMSBT_MAINWINDOW
        return DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref v, sizeof(int)) == 0;
    }

    /// <summary>accent blur behind（透明窗）：AccentState=3 纯模糊无 tint——
    /// tint 是矩形（角部=深色直角块），纯 blur 的角部=模糊桌面=视觉上无边界。</summary>
    private static void SetAccent(IntPtr hwnd)
    {
        var accent = new AccentPolicy
        {
            AccentState = AccentEnableAcrylicBlurBehind, // 4
            AccentFlags = 2,
            GradientColor = GetAccentTintAbgr(), // V7 定妆：深/浅主题自适应 tint（勿用 A=0——实测=厚白纱）
            AnimationId = 0,
        };

        var data = new WindowCompositionAttributeData
        {
            Attribute = WcaAccentPolicy,
            SizeOfData = Marshal.SizeOf(accent),
            Data = Marshal.AllocHGlobal(Marshal.SizeOf(accent)),
        };

        try
        {
            Marshal.StructureToPtr(accent, data.Data, false);
            SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(data.Data);
        }
    }

    /// <summary>accent tint=0（不画）：tint 是 DWM 合成层（整窗矩形）会从 Rgn 角部溢出=红圈残角。
    /// 色罩交给 WPF Border（被 SetWindowRgn 干净裁剪）。</summary>
    private static bool SetBackdrop(IntPtr hwnd)
    {
        var accent = new AccentPolicy
        {
            AccentState = AccentEnableAcrylicBlurBehind,
            AccentFlags = 2,
            // tint=主题色@39%（blur+tint 同层渲染——alpha=0/1 会把整个 blur 关掉！）
            GradientColor = GetTintAbgr(),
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
                    Serilog.Log.Warning("Rgn skip: ActualWidth={W} ActualHeight={H}", window.ActualWidth, window.ActualHeight);
                    return;
                }

                var radius = (int)(8 * GetDpiScale(window)) * 2; // 与 Border CornerRadius=20 一致
                var rgn = CreateRoundRectRgn(0, 0, w + 1, h + 1, radius, radius);
                var ok = SetWindowRgn(hwnd, rgn, true);
                Serilog.Log.Information("Rgn set: {W}x{H} radius={R} result={Ok}", w, h, radius, ok);
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Rgn failed");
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
    /// <summary>accent tint（V7 实证）：accent 的 GradientColor alpha 语义异常（A=0=厚白纱），
    /// 必须用中段 alpha+主题色；深色=(16,16,18)@20%，浅色=(248,246,246)@20%。Pane 通透感的关键一环。</summary>
    private static uint GetAccentTintAbgr()
    {
        try
        {
            if (System.Windows.Application.Current?.Resources["BgWindow"] is System.Windows.Media.SolidColorBrush b)
            {
                var c = b.Color;
                var lum = (0.299 * c.R) + (0.587 * c.G) + (0.114 * c.B);
                return lum < 128 ? 0x32101012u : 0x32F6F6F8u;
            }
        }
        catch
        {
        }

        return 0x32101012u;
    }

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

    private const int AccentEnableBlurBehind = 3; // 纯模糊无 tint（角部=模糊桌面=视觉融合，无直角色块！）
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
