namespace QuickPalette.App.Services;

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

/// <summary>
/// 轻量操作提示（2.5.1）：小圆角卡片淡入→停留→淡出，NoActivate 不抢焦点、
/// 自动销毁零常驻（与暂存坞/轮盘同哲学）。轮盘动作触发时弹在轮盘圆心处（视线所在）。
/// </summary>
public static class ToastService
{
    private static Window? _current;

    /// <summary>弹提示（screenX/Y=物理像素圆心；省略则取光标处）</summary>
    public static void Show(string message, double screenX = double.NaN, double screenY = double.NaN)
    {
        try
        {
            if (double.IsNaN(screenX) || double.IsNaN(screenY))
            {
                // 兜底：光标处
                if (!GetCursorPos(out var p))
                {
                    return;
                }

                screenX = p.X;
                screenY = p.Y;
            }

            // 物理px→DIP（与轮盘同一换算，避免 150% 偏位）
            var scale = 1.0;
            var mon = MonitorFromPoint(new POINT { X = (int)screenX, Y = (int)screenY }, 2);
            if (mon != IntPtr.Zero && GetDpiForMonitor(mon, 0, out var dpiX, out _) == 0 && dpiX > 0)
            {
                scale = dpiX / 96.0;
            }

            var cx = screenX / scale;
            var cy = screenY / scale;

            // 同时只保留一张（新提示顶掉旧的）
            try
            {
                _current?.Close();
            }
            catch
            {
            }

            var text = new TextBlock
            {
                Text = message,
                Foreground = new SolidColorBrush(Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF)),
                FontSize = 13,
                Margin = new Thickness(18, 11, 18, 11),
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            var card = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x24, 0x26, 0x2B)),
                CornerRadius = new CornerRadius(10),
                Child = text,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    BlurRadius = 18,
                    ShadowDepth = 2,
                    Opacity = 0.45,
                },
            };

            var win = new Window
            {
                Title = "toast",
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                Topmost = true,
                ShowInTaskbar = false,
                ShowActivated = false,
                SizeToContent = SizeToContent.WidthAndHeight,
                Content = card,
            };

            _current = win;

            // 先量尺寸再定位（圆心对齐提示卡）
            win.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var w = win.DesiredSize.Width;
            var h = win.DesiredSize.Height;
            win.Left = cx - (w / 2);
            win.Top = cy - (h / 2);
            win.Opacity = 0;
            win.Show();

            // 对截屏/录屏隐形（2.6.1）：提示卡不入截图/录屏；演示模式放开。瞬态注册不积表。
            DemoMode.ApplyTransient(new System.Windows.Interop.WindowInteropHelper(win).Handle);

            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120));
            win.BeginAnimation(Window.OpacityProperty, fadeIn);

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1300) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(220));
                fadeOut.Completed += (_, _) =>
                {
                    try
                    {
                        win.BeginAnimation(Window.OpacityProperty, null);
                        win.Close();
                    }
                    catch
                    {
                    }

                    if (ReferenceEquals(_current, win))
                    {
                        _current = null;
                    }
                };
                win.BeginAnimation(Window.OpacityProperty, fadeOut);
            };
            timer.Start();
        }
        catch
        {
        }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct POINT
    {
        public int X, Y;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT pt);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);

    [System.Runtime.InteropServices.DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hMonitor, int type, out uint dpiX, out uint dpiY);
}
