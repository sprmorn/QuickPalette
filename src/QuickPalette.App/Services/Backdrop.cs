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

    /// <summary>对窗口开启 acrylic 磨砂（幂等）。
    /// 注意：透明窗（AllowsTransparency）与 accent 冲突会渲染黑边——自动跳过。</summary>
    public static void Apply(Window window)
    {
        try
        {
            if (window.AllowsTransparency)
            {
                return; // 透明窗+accent=黑边（实测），保持原半透明样式
            }

            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            // AcrylicBlurBehind：整窗背后系统级磨砂（Win10 1803+ / Win11 全支持）
            var accent = new AccentPolicy
            {
                AccentState = AccentEnableAcrylicBlurBehind,
                AccentFlags = 2,
                GradientColor = 0x00000000, // tint 由 WPF 半透明背景负责（深浅主题各配 BgGlass）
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
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Acrylic backdrop apply failed");
        }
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
}
