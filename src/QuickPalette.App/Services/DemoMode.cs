namespace QuickPalette.App.Services;

using System.Runtime.InteropServices;

/// <summary>
/// 演示模式：临时放开提示卡/细条条/遮罩等窗口的“对截屏隐形”保护（WDA），
/// 便于产品演示与宣传素材拍摄。默认关闭（恢复常态后一切照旧）。
/// </summary>
public static class DemoMode
{
    private static readonly object Gate = new();
    private static readonly List<IntPtr> Applied = new();

    /// <summary>true = 窗口可被截屏/录屏拍到</summary>
    public static bool VisibleToCapture { get; private set; }

    /// <summary>窗口显示时调用：按当前演示状态设置截屏可见性，并登记以便热切换</summary>
    public static void Apply(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        lock (Gate)
        {
            if (!Applied.Contains(hwnd))
            {
                Applied.Add(hwnd);
            }

            SetAffinity(hwnd, VisibleToCapture);
        }
    }

    /// <summary>瞬态窗口（toast 等即生即毁）：只按当前演示状态设置一次，不登记热切换
    /// ——避免短命句柄在登记表里无限堆积（2.6.1）。</summary>
    public static void ApplyTransient(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        lock (Gate)
        {
            SetAffinity(hwnd, VisibleToCapture);
        }
    }

    /// <summary>切换演示模式：对所有已登记窗口立即生效</summary>
    public static void SetVisible(bool visible)
    {
        lock (Gate)
        {
            VisibleToCapture = visible;
            foreach (var hwnd in Applied)
            {
                SetAffinity(hwnd, visible);
            }
        }
    }

    private static void SetAffinity(IntPtr hwnd, bool visible)
    {
        try
        {
            // 0x11 = WDA_EXCLUDEFROMCAPTURE（对截屏/录屏隐形）；0 = 正常可见
            SetWindowDisplayAffinity(hwnd, visible ? 0u : 0x11u);
        }
        catch
        {
            // 窗口已销毁等
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);
}
