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
/// 拖拽暂存坞（屏幕右下角小窗）：真拖动（文件/文字 OLE 拖放）悬至坞上方时现形，
/// 落入即记录。显示由 DragDockWatcher 鼠标钩子驱动"武装态"+ OLE DragEnter 确认：
/// 【实证 2026-11-27 探针 v4】待命=Hidden（不吞角落点击）；拖动中=Visible+Opacity=0
/// （隐形但 OLE 可命中，T2 实证 DragEnter 正常）；DragEnter=现形（只有真拖才会到这一步，
/// 拖窗口/框选/拖滑块永不现形）；构造即 Opacity=0 → 启动零闪。
/// </summary>
public class DropDockWindow : Window
{
    private readonly ClipboardHistoryStore _store;
    private readonly Action? _onStored;
    private DateTime _lastStoredAt = DateTime.MinValue;
    private DispatcherTimer? _hideTimer;

    public DropDockWindow(ClipboardHistoryStore store, Action? onStored = null)
    {
        _store = store;
        _onStored = onStored;

        Title = "暂存坞";
        WindowStyle = WindowStyle.None;
        // （历史注释"透明窗拖放失效"已被 2026-11-27 探针 v4 证伪：AllowsTransparency/Opacity=0
        // 窗口 OLE DragEnter 实测正常；当年真凶是"拖动中移动窗口"。此处保持 AllowsTransparency=false
        // 只因无需透明，非拖放限制。）
        AllowsTransparency = false;
        Background = (Brush)FindResource("BgWindow");
        ShowInTaskbar = false;
        Topmost = true;
        AllowDrop = true;
        Width = 280;
        Height = 92;
        // 启动零闪关键：构造即全透明，Show() 首帧渲染的就是透明（旧版 Opacity=1 起步 → 右下角一闪）
        Opacity = 0;
        Visibility = Visibility.Hidden;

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

        // 拖放事件挂 Border（元素级最可靠）+ Window 级双保险。
        // DragEnter=真拖动确认（探针 v4 实证文件/文字拖均送达）→ 现形；DragLeave → 延迟收起
        border.DragEnter += (_, e) => { Serilog.Log.Information("DockState: DragEnter(Border)"); Window_DragOver(this, e); ShowInPlace(); };
        border.DragOver += Window_DragOver;
        border.DragLeave += (_, _) => { ResetHighlight(border); Serilog.Log.Information("DockState: DragLeave(Border)"); ScheduleHide(); };
        border.Drop += Window_Drop;
        DragEnter += (_, e) => { Serilog.Log.Information("DockState: DragEnter(Window)"); Window_DragOver(this, e); ShowInPlace(); };
        DragOver += Window_DragOver;
        DragLeave += (_, _) => { Serilog.Log.Information("DockState: DragLeave(Window)"); ScheduleHide(); };
        Drop += Window_Drop;

        Loaded += (_, _) =>
        {
            Backdrop.Apply(this); // 磨砂玻璃（系统合成，零内存）
            // 常驻右下角真实位置（此后永不移动——拖动中移动窗口会让系统拖放命中失灵）
            var area = SystemParameters.WorkArea;
            Left = area.Right - Width - 16;
            Top = area.Bottom - Height - 16;
            Disarm(); // 待命：Hidden（不吞角落点击；构造已 Opacity=0，启动零闪）
        };
    }

    /// <summary>武装态（鼠标按下并移动时由钩子延迟调用）：Visible+Opacity=0。
    /// 不可见但可被 OLE 命中（探针 v4 T2 实证）——此刻鼠标按住不存在"点击透传"需求，无副作用。
    /// 延迟一拍调用很重要：保证发起拖动的那次点击先送达原窗口。</summary>
    public void Arm()
    {
        Visibility = Visibility.Visible;
        IsHitTestVisible = true; // 不能 false——T1 实证 IsHitTestVisible=false 会挡 OLE 命中
        Opacity = 0;
        Serilog.Log.Information("DockState: Arm(Visible+alpha0)");
    }

    /// <summary>解除武装（松手后调用）：Hidden=不可见、不吞点击、不参与任何命中。</summary>
    public void Disarm()
    {
        _hideTimer?.Stop();
        Opacity = 0;
        Visibility = Visibility.Hidden;
        Serilog.Log.Information("DockState: Disarm(Hidden)");
    }

    /// <summary>现形（仅 OLE DragEnter=真文件/文字拖动悬至坞上时调用）：显示并接收命中。窗口位置不动。</summary>
    public void ShowInPlace()
    {
        _hideTimer?.Stop();
        Visibility = Visibility.Visible;
        IsHitTestVisible = true;
        Opacity = 1;
        Serilog.Log.Information("DockState: ShowInPlace(alpha1) ★真拖确认");
    }

    /// <summary>视觉收起（拖出/落入后调用）：透明但保持武装，直到钩子 Disarm。</summary>
    public void MoveAway()
    {
        Opacity = 0;
        Serilog.Log.Information("DockState: MoveAway(alpha0)");
    }

    /// <summary>延迟视觉收起（拖出边缘的 Enter/Leave 抖动抑制）</summary>
    private void ScheduleHide()
    {
        _hideTimer?.Stop();
        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            MoveAway();
        };
        _hideTimer.Start();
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

                if (files.Count > 0 && (DateTime.Now - _lastStoredAt).TotalMilliseconds > 800)
                {
                    _lastStoredAt = DateTime.Now;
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

                        MoveAway(); // 反馈结束视觉收起
                    };
                    t.Start();
                }
            }
        }
        catch
        {
        }
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        // 无条件接受；e.Handled=false 让系统更新拖动图标（禁止符号是反馈未刷新的视觉误导）
        e.Effects = DragDropEffects.Copy;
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
            var formats = e.Data.GetFormats();
            Serilog.Log.Information("Drop dock Drop formats: {Formats}", string.Join(",", formats));

            var stored = false;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                _lastStoredAt = DateTime.Now;
                _store.Record("files", null, files.ToList(), null, "拖入暂存坞");
                stored = true;
            }
            else if (e.Data.GetDataPresent(DataFormats.UnicodeText) || e.Data.GetDataPresent(DataFormats.Text))
            {
                var text = e.Data.GetData(DataFormats.UnicodeText) as string ?? e.Data.GetData(DataFormats.Text) as string;
                if (!string.IsNullOrWhiteSpace(text))
                {
                    _lastStoredAt = DateTime.Now;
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
/// 拖动状态观察者：WH_MOUSE_LL 低级鼠标钩子只负责"武装/解除"，不再做拖动判定——
/// 【探针 v4 定案】真拖动的确认信号是 OLE DragEnter（只有文件/文字真拖才会触发）。
/// 钩子在"鼠标按下+移动"时把坞切成 Visible+Opacity=0（隐形但 OLE 可命中，拖动中无点击可吞），
/// 真拖悬至坞上 → DragEnter 现形；拖窗口/框选等伪拖动全程隐形不现形。
/// 触发必须延迟一拍（BeginInvoke），保证发起拖动的那次点击先送达原窗口。
/// </summary>
public class DragDockWatcher : IDisposable
{
    private readonly DropDockWindow _dock;
    private IntPtr _hook;
    private LowLevelMouseProc? _proc; // 防 GC 回收钩子委托
    private bool _pressTracked;
    private bool _armed;
    private DispatcherTimer? _settleTimer;

    public DragDockWatcher(ClipboardHistoryStore store, Action? onStored)
    {
        _dock = new DropDockWindow(store, onStored);
    }

    public void Start()
    {
        if (!_dock.IsVisible)
        {
            _dock.Show(); // 构造已 Opacity=0：首帧即透明，无启动闪现
        }

        _dock.Disarm(); // 初始待命：Hidden

        if (_hook == IntPtr.Zero)
        {
            _proc = MouseProc; // 固化委托（被 GC 则钩子崩）
            using var curProc = System.Diagnostics.Process.GetCurrentProcess();
            using var curModule = curProc.MainModule!;
            _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(curModule.ModuleName), 0);
            Serilog.Log.Information("DragDock mouse hook installed: {Ok}", _hook != IntPtr.Zero);
        }
    }

    public void Stop() => Unhook();

    /// <summary>强制收起（如设置关闭该功能）</summary>
    public void HideDock()
    {
        _dock.Disarm();
        _pressTracked = false;
        _armed = false;
    }

    private void OnArm()
    {
        if (!_armed)
        {
            _armed = true;
            _dock.Arm();
            Serilog.Log.Information("DragDock: armed (invisible, OLE-hit-testable)");
        }
    }

    private void OnDragEnd()
    {
        _settleTimer?.Stop();
        _settleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _settleTimer.Tick += (_, _) =>
        {
            _settleTimer.Stop();
            _armed = false;
            _dock.Disarm();
            Serilog.Log.Information("DragDock: button up, dock disarmed");
        };
        _settleTimer.Start();
    }

    private int _hookLogBudget = 8; // 诊断期采样：只记前几个事件

    private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0)
            {
                var msg = (int)wParam;
                if (_hookLogBudget > 0)
                {
                    _hookLogBudget--;
                    Serilog.Log.Information("DragDock hook msg=0x{Msg:X4} press={Press} armed={Armed}", msg, _pressTracked, _armed);
                }

                switch (msg)
                {
                    case WmLbuttondown:
                    case WmRbuttondown:
                        _pressTracked = true;
                        break;
                    case WmMousemove:
                        // 按下后首次移动 → 延迟武装（发起拖动的点击已先送达原窗口）
                        if (_pressTracked && !_armed)
                        {
                            _dock.Dispatcher.BeginInvoke(OnArm);
                        }

                        break;
                    case WmLbuttonup:
                    case WmRbuttonup:
                        if (_pressTracked)
                        {
                            _pressTracked = false;
                            if (_armed)
                            {
                                _dock.Dispatcher.BeginInvoke(OnDragEnd);
                            }
                        }

                        break;
                }
            }
        }
        catch
        {
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private void Unhook()
    {
        if (_hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        Unhook();
        try
        {
            _dock.Close();
        }
        catch
        {
        }
    }

    private const int WH_MOUSE_LL = 14;
    private const int WmMousemove = 0x0200;
    private const int WmLbuttondown = 0x0201;
    private const int WmLbuttonup = 0x0202;
    private const int WmRbuttondown = 0x0204;
    private const int WmRbuttonup = 0x0205;

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);
}
