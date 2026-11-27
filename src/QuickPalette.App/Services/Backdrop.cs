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

            // 禁 DWM 自动圆角（Win11 对普通窗自动圆角与 WindowChrome 自绘圆角叠加=角部白点）
            var noRound = 1; // DWMWCP_DO_NOT_ROUND
            DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref noRound, sizeof(int));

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

    /// <summary>Mica(2) 优先（Pane 的 HostBackdropBrush 同族=壁纸取色模糊），回退 Acrylic(3)</summary>
    private static bool SetBackdrop(IntPtr hwnd)
    {
        var value = 2; // DWMSBT_MAINWINDOW = Mica
        if (DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref value, sizeof(int)) == 0 && value == 2)
        {
            return true;
        }

        value = 3; // DWMSBT_TRANSIENTWINDOW = Acrylic
        return DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref value, sizeof(int)) == 0;
    }

    private const int DwmwaSystemBackdropType = 38;
    private const int DwmwaWindowCornerPreference = 33;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
