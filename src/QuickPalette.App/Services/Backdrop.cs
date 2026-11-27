namespace QuickPalette.App.Services;

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

/// <summary>
/// 磨砂玻璃背景（Pane 风格）：SetWindowCompositionAttribute + AcrylicBlurBehind。
/// 系统合成器渲染——内存零开销；Win10 1803+ / Win11 原生兼容。
/// 用法：XAML 窗口属性 acrylic:Backdrop.IsEnabled="True"，
/// 窗口/Border 背景用半透明主题色（BgGlass）让磨砂透出。
/// </summary>
public static class Backdrop
{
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

    /// <summary>对窗口开启磨砂（幂等，可重复调用=每次刷新）。
    /// Win11：DWM 原生亚克力（DWMSBT_TRANSIENTWINDOW，系统真模糊）；
    /// Win10：**不加磨砂**（产品规则：Win10 走纯色版）。</summary>
    public static void Apply(Window window)
    {
        try
        {
            if (Environment.OSVersion.Version.Build < 22000)
            {
                return; // Win10 = 纯色版（不加任何模糊）
            }

            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            // Win11：DWM 原生亚克力 backdrop（真模糊）——幂等，随时可重刷
            var ok = TrySetDwmBackdrop(hwnd);
            Serilog.Log.Information("Backdrop applied to {Win}: {Ok}", window.Title, ok);
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Acrylic backdrop apply failed");
        }
    }

    private const int AccentEnableAcrylicBlurBehind = 4;
    private const int WcaAccentPolicy = 19;

    /// <summary>Win11 DWM 亚克力（DWMSBT_TRANSIENTWINDOW=3）；
    /// 旧版 Win11（22621-）回退 Mica(2)；全失败返回 false（调用方降级纯色）</summary>
    private static bool TrySetDwmBackdrop(IntPtr hwnd)
    {
        try
        {
            if (Environment.OSVersion.Version.Build < 22000)
            {
                return false; // Win10
            }

            var value = 3; // DWMSBT_TRANSIENTWINDOW = 亚克力磨砂
            if (DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref value, sizeof(int)) == 0)
            {
                return true;
            }

            value = 2; // DWMSBT_MAINWINDOW = Mica（旧版 Win11 回退）
            return DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref value, sizeof(int)) == 0;
        }
        catch
        {
            return false;
        }
    }

    private const int DwmwaSystemBackdropType = 38;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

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
}
