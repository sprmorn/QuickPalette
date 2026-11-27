namespace QuickPalette.App.Services;

using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using QuickPalette.App.Screenshot;
using QuickPalette.Infrastructure.Storage;

/// <summary>
/// 拖拽暂存坞（屏幕右下角小窗）：拖动文件/文字时出现"拖动到此处暂存至中转站"，
/// 松手落入即记录。显示/隐藏由 DragDockWatcher 按鼠标拖动状态驱动。
/// </summary>
public class DropDockWindow : Window
{
    private readonly ClipboardHistoryStore _store;
    private readonly Action? _onStored;

    public DropDockWindow(ClipboardHistoryStore store, Action? onStored = null)
    {
        _store = store;
        _onStored = onStored;

        Title = "暂存坞";
        WindowStyle = WindowStyle.None;
        // 关键：不用 AllowsTransparency（layered 窗口与拖放机制不兼容——
        // 实测 OLE 与 WM_DROPFILES 在透明窗上均无法触发）
        AllowsTransparency = false;
        Background = (Brush)FindResource("BgWindow");
        ShowInTaskbar = false;
        Topmost = true;
        AllowDrop = true;
        Width = 280;
        Height = 92;
        ShowActivated = true;

        // Win11 系统圆角（普通窗口下自动；WindowChrome 显式保底）
        System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
        {
            CornerRadius = new CornerRadius(12),
            GlassFrameThickness = new Thickness(0),
            ResizeBorderThickness = new Thickness(0),
            CaptionHeight = 0,
        });

        var border = new Border
        {
            Background = Brushes.Transparent,
            BorderBrush = (Brush)FindResource("BgWindowBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            AllowDrop = true, // 元素级接收拖放（双保险）
        };

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var icon = ToolbarIcons.Create("ui-upload", 26, (Brush)FindResource("TextPrimary"));
        stack.Children.Add(new ContentControl
        {
            Content = icon,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        var hint = new TextBlock
        {
            Text = "拖动到此处暂存至中转站",
            Foreground = (Brush)FindResource("TextPrimary"),
            FontSize = 12.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0),
        };
        stack.Children.Add(hint);
        border.Child = stack;
        Content = border;

        // 拖放事件挂 Border（元素级最可靠）+ Window 级双保险
        border.DragEnter += Window_DragOver;
        border.DragOver += Window_DragOver;
        border.DragLeave += (_, _) => ResetHighlight(border);
        border.Drop += Window_Drop;
        DragOver += Window_DragOver;
        Drop += Window_Drop;

        Loaded += (_, _) =>
        {
            // 常驻右下角真实位置（此后永不移动——拖动中移动窗口会让系统拖放命中失灵）
            var area = SystemParameters.WorkArea;
            Left = area.Right - Width - 16;
            Top = area.Bottom - Height - 16;
            MoveAway(); // 待命：全透明+不命中（对用户不可见、不挡任何拖放）
        };
    }

    /// <summary>Win32 shell 拖放（WM_DROPFILES）：对 layered/topmost 窗口 100% 可靠，
    /// 不依赖 WPF OLE 拖放（本窗口上 OLE 实测不通）。</summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;

            // 关键：WS_EX_NOACTIVATE=永不激活——拖动经过时若窗口被激活，
            // 拖动源（资源管理器）会立即取消拖动（拖动图=文件图标随即消失！）
            // WS_EX_TOOLWINDOW=不进任务栏/Alt+Tab
            var exStyle = GetWindowLong(hwnd, GwlExstyle);
            SetWindowLong(hwnd, GwlExstyle, exStyle | WsExNoActivate | WsExToolWindow);

            DragAcceptFiles(hwnd, true);
            System.Windows.Interop.HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
            Serilog.Log.Information("Drop dock ready (WM_DROPFILES+NOACTIVATE, hwnd=0x{Hwnd:X})", hwnd.ToInt64());
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "DragAcceptFiles init failed");
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmDropfiles)
        {
            handled = true;
            try
            {
                var hDrop = wParam;
                var count = DragQueryFile(hDrop, 0xFFFFFFFF, null, 0);
                var files = new List<string>();
                for (uint i = 0; i < count; i++)
                {
                    var sb = new StringBuilder(1024);
                    if (DragQueryFile(hDrop, i, sb, 1024) > 0)
                    {
                        files.Add(sb.ToString());
                    }
                }

                DragFinish(hDrop);

                if (files.Count > 0)
                {
                    _store.Record("files", null, files, null, "拖入暂存坞");
                    Serilog.Log.Information("Drop dock stored {Count} files (WM_DROPFILES)", files.Count);
                    ShowStoredFeedback();
                    _onStored?.Invoke();
                }
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "WM_DROPFILES handle failed");
            }
        }

        return IntPtr.Zero;
    }

    /// <summary>落入成功视觉反馈："已暂存 ✓"</summary>
    private void ShowStoredFeedback()
    {
        try
        {
            if (Content is Border b)
            {
                ResetHighlight(b);
                var hint = FindHint(b);
                if (hint != null)
                {
                    hint.Text = "已暂存 ✓";
                    var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
                    t.Tick += (_, _) =>
                    {
                        t.Stop();
                        try
                        {
                            hint.Text = "拖动到此处暂存至中转站";
                        }
                        catch
                        {
                        }
                    };
                    t.Start();
                }
            }
        }
        catch
        {
        }
    }

    /// <summary>现形（拖动中调用）：透明度恢复 + 接收命中。窗口位置不动。</summary>
    public void ShowInPlace()
    {
        Opacity = 1;
        IsHitTestVisible = true;
    }

    /// <summary>待命（松手后调用）：全透明+不命中。窗口位置不动。</summary>
    public void MoveAway()
    {
        Opacity = 0;
        IsHitTestVisible = false;
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        var ok = e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Text);
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        Serilog.Log.Debug("Drop dock DragOver ok={Ok}", ok);

        // 拖入时高亮提示
        if (Content is Border b && e.Effects == DragDropEffects.Copy)
        {
            b.BorderBrush = (Brush)FindResource("AccentBrush");
            b.BorderThickness = new Thickness(2);
        }
    }

    private void ResetHighlight(Border b)
    {
        b.BorderBrush = (Brush)FindResource("BgWindowBorder");
        b.BorderThickness = new Thickness(1);
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        try
        {
            var stored = false;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                _store.Record("files", null, files.ToList(), null, "拖入暂存坞");
                stored = true;
            }
            else if (e.Data.GetDataPresent(DataFormats.UnicodeText) || e.Data.GetDataPresent(DataFormats.Text))
            {
                var text = e.Data.GetData(DataFormats.UnicodeText) as string ?? e.Data.GetData(DataFormats.Text) as string;
                if (!string.IsNullOrWhiteSpace(text))
                {
                    _store.Record("text", text, null, null, "拖入暂存坞");
                    stored = true;
                }
            }

            e.Handled = true;

            if (Content is Border b)
            {
                ResetHighlight(b);
                if (stored)
                {
                    // 落入成功视觉反馈：短暂"已暂存"确认
                    var hint = FindHint(b);
                    if (hint != null)
                    {
                        hint.Text = "已暂存 ✓";
                        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
                        t.Tick += (_, _) =>
                        {
                            t.Stop();
                            try
                            {
                                hint.Text = "拖动到此处暂存至中转站";
                            }
                            catch
                            {
                            }
                        };
                        t.Start();
                    }

                    Serilog.Log.Information("Drop dock stored {Kind}", e.Data.GetDataPresent(DataFormats.FileDrop) ? "files" : "text");
                    _onStored?.Invoke();
                }
                else
                {
                    Serilog.Log.Information("Drop dock: unsupported data");
                }
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Drop dock store failed");
        }
    }

    private static TextBlock? FindHint(DependencyObject root)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock tb && tb.Text.Contains("暂存"))
            {
                return tb;
            }

            var found = FindHint(child);
            if (found != null)
            {
                return found;
            }
        }

        return null;
    }

    private const int WmDropfiles = 0x0233;
    private const int GwlExstyle = -20;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("shell32.dll")]
    private static extern void DragAcceptFiles(IntPtr hWnd, bool fAccept);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFile(IntPtr hDrop, uint iFile, StringBuilder? lpszFile, uint cch);

    [DllImport("shell32.dll")]
    private static extern void DragFinish(IntPtr hDrop);
}

/// <summary>
/// 拖动状态观察者：左键按住且移动超过阈值 → 判定"正在拖动"→显示暂存坞；
/// 松开后延迟收起。轮询 160ms，开销可忽略。
/// </summary>
public class DragDockWatcher : IDisposable
{
    private readonly DispatcherTimer _timer;
    private readonly DropDockWindow _dock;
    private bool _shown;
    private POINT _pressAt;
    private bool _pressTracked;

    public DragDockWatcher(ClipboardHistoryStore store, Action? onStored)
    {
        _dock = new DropDockWindow(store, onStored);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
        _timer.Tick += (_, _) => Poll();
    }

    public void Start()
    {
        // 常驻（右下角、待命态）：拖放目标必须在拖动开始前就存在，OLE/shell 才认
        if (!_dock.IsVisible)
        {
            _dock.Show();
        }

        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    /// <summary>强制收起（如设置关闭该功能）</summary>
    public void HideDock()
    {
        _dock.MoveAway();
        _shown = false;
    }

    private void Poll()
    {
        try
        {
            var lDown = (GetAsyncKeyState(0x01) & 0x8000) != 0;
            if (lDown)
            {
                GetCursorPos(out var p);
                if (!_pressTracked)
                {
                    _pressAt = p;
                    _pressTracked = true;
                }

                var dx = p.X - _pressAt.X;
                var dy = p.Y - _pressAt.Y;
                var moved = (dx * dx) + (dy * dy) > 100 * 100; // 移动超 100px 视为拖动

                if (moved && !_shown)
                {
                    _dock.ShowInPlace();
                    _shown = true;
                }
            }
            else
            {
                _pressTracked = false;
                if (_shown)
                {
                    // 松开后延迟收起（给 Drop 留时间）
                    var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                    t.Tick += (_, _) =>
                    {
                        t.Stop();
                        if (_shown && (GetAsyncKeyState(0x01) & 0x8000) == 0)
                        {
                            _dock.MoveAway();
                            _shown = false;
                        }
                    };
                    t.Start();
                }
            }
        }
        catch
        {
            // 轮询异常不影响主程序
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        try
        {
            _dock.Close();
        }
        catch
        {
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);
}
