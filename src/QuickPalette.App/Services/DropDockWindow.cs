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
    private readonly Brush _solidBg;
    private readonly Border _border;
    private DateTime _lastStoredAt = DateTime.MinValue;
    private DispatcherTimer? _hideTimer;

    public DropDockWindow(ClipboardHistoryStore store, Action? onStored = null)
    {
        _store = store;
        _onStored = onStored;

        Title = "暂存坞";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = false;
        _solidBg = (Brush)FindResource("BgWindow");
        Background = _solidBg;
        ShowInTaskbar = false;
        Topmost = true;
        AllowDrop = true;
        Width = 280;
        Height = 92;
        // 常驻右下角真实位置（构造即定，此后永不移动——拖动中移动窗口会让系统拖放命中失灵）
        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - 16;
        Top = area.Bottom - Height - 16;
        // 启动零闪：构造即 Hidden，且永不 Show()（EnsureHandle 建句柄不显示）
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
        _border = border;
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

        // 2.2.0：原 Loaded→Disarm() 是旧形态的启动防闪仪式——按需建窗形态下它会在
        // 现形 21ms 后把窗藏掉（用户实测'拖文件坞不出现'的总根源），已移除。
    }

    /// <summary>创建窗口句柄但不显示（EnsureHandle）——启动零闪的终极解法：
    /// Show() 首帧会画出窗体底色（快闪实证帧），EnsureHandle 无 WS_VISIBLE，
    /// 直到 Arm() 首次显示为止屏幕上零像素。OnSourceInitialized 在此触发（DragAcceptFiles/WndProc 就绪）。</summary>
    public void CreateHidden()
    {
        _ = new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
    }

    /// <summary>武装态（鼠标按下并移动时由钩子延迟调用）：贴"背景截图底板"伪装隐形。
    /// 【1.8.97 根治实证】Windows 在 OLE 拖动循环期间挂起 layered 窗口的透明合成——
    /// Opacity=0 武装态会露馅成白色窗体（用户实拍+探针双实证）；故放弃透明魔法，
    /// 改用不透明窗口+身后像素底板：视觉=不存在，OLE 命中=正常。
    /// 延迟一拍调用很重要：保证发起拖动的那次点击先送达原窗口。</summary>
    public void Arm()
    {
        var plate = CaptureBackground();
        if (plate != null)
        {
            Background = new ImageBrush(plate) { Stretch = Stretch.Fill };
        }

        _border.Visibility = Visibility.Collapsed; // 藏起图标/文案，只留底板
        Visibility = Visibility.Visible;
        IsHitTestVisible = true; // 不能 false——探针 v4 T1 实证 IsHitTestVisible=false 会挡 OLE 命中
        SetClickThrough(true); // 2.1.0：武装态鼠标完全穿透（桌面框选/点击无感）；真拖由 SysDragImage 轮询检出后撤除
        Serilog.Log.Information("DockState: Arm(底板伪装) plate={Has}", plate != null);
    }

    /// <summary>解除武装（松手后调用）：Hidden=不可见、不吞点击、不参与任何命中。</summary>
    public void Disarm()
    {
        _hideTimer?.Stop();
        Visibility = Visibility.Hidden;
        _border.Visibility = Visibility.Visible;
        Background = _solidBg;
        SetClickThrough(true); // 防御性穿透（Hidden 态本就不参与命中）
        Serilog.Log.Information("DockState: Disarm(Hidden)");
    }

    /// <summary>鼠标穿透开关（WS_EX_TRANSPARENT）：武装态开启=桌面框选/点击完全无感；
    /// 真拖现形时关闭=接收拖放。2.1.0：用户实测'选框时才看得到它且挡操作'。</summary>
    private void SetClickThrough(bool through)
    {
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            var ex = GetWindowLong(hwnd, GwlExstyle);
            SetWindowLong(hwnd, GwlExstyle, through ? ex | WsExTransparent : ex & ~WsExTransparent);
        }
        catch
        {
        }
    }

    /// <summary>现形（真拖确认）：真坞面板。窗口位置不动。幂等（拖影轮询会重复调用）。</summary>
    public void ShowInPlace()
    {
        if (Visibility == Visibility.Visible && _border.Visibility == Visibility.Visible)
        {
            return; // 已现形
        }

        _hideTimer?.Stop();
        Visibility = Visibility.Visible;
        IsHitTestVisible = true;
        SetClickThrough(false); // 真拖现形：撤除穿透，否则文件丢不进坞
        Background = _solidBg;
        _border.Visibility = Visibility.Visible;
        Serilog.Log.Information("DockState: ShowInPlace ★真拖确认");
    }

    /// <summary>视觉收起（拖出/落入后调用）：直接隐藏（2.2.0 按需形态——不再走旧的底板伪装）。</summary>
    public void MoveAway()
    {
        if (Visibility == Visibility.Visible && _border.Visibility == Visibility.Visible)
        {
            _hideTimer?.Stop();
            Visibility = Visibility.Hidden;
            Serilog.Log.Information("DockState: MoveAway(Hidden)");
        }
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

    /// <summary>截取窗口身后的屏幕像素作底板（武装态伪装用）</summary>
    private ImageSource? CaptureBackground()
    {
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r))
            {
                return null;
            }

            var w = r.Right - r.Left;
            var h = r.Bottom - r.Top;
            if (w <= 0 || h <= 0)
            {
                return null;
            }

            using var bmp = new System.Drawing.Bitmap(w, h);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(r.Left, r.Top, 0, 0, new System.Drawing.Size(w, h));
            }

            var hBitmap = bmp.GetHbitmap();
            try
            {
                var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                    hBitmap, IntPtr.Zero, Int32Rect.Empty,
                    System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally
            {
                DeleteObject(hBitmap);
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Dock plate capture failed");
            return null;
        }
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
    private const int WsExTransparent = 0x00000020; // 鼠标穿透：输入不归本窗，桌面框选/点击无感

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect lpRect);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("shell32.dll")]
    private static extern void DragAcceptFiles(IntPtr hWnd, bool fAccept);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFile(IntPtr hDrop, uint iFile, StringBuilder? lpszFile, uint cch);

    [DllImport("shell32.dll")]
    private static extern void DragFinish(IntPtr hDrop);
}
/// <summary>
/// 拖动观察者（2.2.0 无常驻形态）：不装任何全局钩子、不留任何常驻窗口——
/// 仅用 FindWindow("SysDragImage") 轮询（250ms）判定壳层拖动（文件/带拖影的文字拖，
/// 探针 v7 实证：拖动开始 ~300ms 诞生 SysDragImage 窗、结束即销毁；拖窗/框选永不出现）。
/// 检出拖动才创建 DropDockWindow 并现形；拖动结束立刻 Close() 销毁——
/// 空闲时进程里零钩子、零隐藏窗，杜绝被游戏反作弊（腾讯 ACE 等）误判的表面积。
/// 【用户关切 2026-11-29】常驻隐形窗 + WH_MOUSE_LL 钩子正是反作弊最敏感的组合，全部移除。
/// </summary>
public class DragDockWatcher : IDisposable
{
    private DropDockWindow? _dock;
    private DispatcherTimer? _poll;
    private int _goneTicks; // SysDragImage 连续消失计数（1 拍宽限，防销毁竞态）

    public DragDockWatcher(ClipboardHistoryStore store, Action? onStored)
    {
        _store = store;
        _onStored = onStored;
    }

    private readonly ClipboardHistoryStore _store;
    private readonly Action? _onStored;

    public void Start()
    {
        if (_poll != null)
        {
            return;
        }

        _poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _poll.Tick += (_, _) => Tick();
        _poll.Start();
        Serilog.Log.Information("DragDock watcher started (poll-only, no hooks, no resident window)");
    }

    public void Stop()
    {
        _poll?.Stop();
        _poll = null;
        DestroyDock();
    }

    /// <summary>强制收起（如设置关闭该功能）</summary>
    public void HideDock() => DestroyDock();

    private void Tick()
    {
        try
        {
            var dragging = FindWindow("SysDragImage", null) != IntPtr.Zero;
            if (dragging)
            {
                _goneTicks = 0;
                if (_dock == null)
                {
                    _dock = new DropDockWindow(_store, _onStored);
                    _dock.CreateHidden(); // 建句柄不 Show（零闪）
                    _dock.ShowInPlace();  // 真拖已确认 → 直接现形
                    Serilog.Log.Information("DragDock: SysDragImage 检出 → 按需建窗现形");
                }
            }
            else if (_dock != null)
            {
                // 【2.2.2 闪烁根治】SysDragImage 在"悬停于放置目标"时会周期性消失
                // （实证：悬停 500ms+ 即被误销毁又重建=闪烁）——只有鼠标键也松开
                // （拖动真正结束）才计销毁宽限；悬停期间按钮按着 → 绝不销毁。
                if (!AnyMouseButtonDown())
                {
                    _goneTicks++;
                    if (_goneTicks >= 2) // 1 拍宽限：防拖动结束/落坞瞬间的销毁竞态
                    {
                        DestroyDock();
                        Serilog.Log.Information("DragDock: 拖动结束 → 窗口已销毁（零常驻）");
                    }
                }
                else
                {
                    _goneTicks = 0;
                }
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "DragDock tick failed");
        }
    }

    /// <summary>任一鼠标键按住中（拖动/悬停不松手）</summary>
    private static bool AnyMouseButtonDown() =>
        (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private void DestroyDock()
    {
        try
        {
            _dock?.Close();
        }
        catch
        {
        }

        _dock = null;
        _goneTicks = 0;
    }

    public void Dispose() => Stop();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);
}
