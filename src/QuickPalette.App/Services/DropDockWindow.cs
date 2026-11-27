namespace QuickPalette.App.Services;

using System.Runtime.InteropServices;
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
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        AllowDrop = true;
        Width = 280;
        Height = 92;
        ShowActivated = false;

        var border = new Border
        {
            Background = (Brush)FindResource("BgWindow"),
            BorderBrush = (Brush)FindResource("BgWindowBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Margin = new Thickness(6),
        };

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var icon = ToolbarIcons.Create("ui-upload", 26, (Brush)FindResource("TextPrimary"));
        stack.Children.Add(new ContentControl
        {
            Content = icon,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        stack.Children.Add(new TextBlock
        {
            Text = "拖动到此处暂存至中转站",
            Foreground = (Brush)FindResource("TextPrimary"),
            FontSize = 12.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 0),
        });
        border.Child = stack;
        Content = border;

        DragOver += Window_DragOver;
        Drop += Window_Drop;

        Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - Width - 16;
            Top = area.Bottom - Height - 16;
        };
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Text)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;

        // 拖入时高亮提示
        if (Content is Border b)
        {
            b.BorderBrush = (Brush)FindResource("AccentBrush");
            b.BorderThickness = new Thickness(2);
        }
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        try
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                _store.Record("files", null, files.ToList(), null, "拖入暂存坞");
                _onStored?.Invoke();
            }
            else if (e.Data.GetDataPresent(DataFormats.UnicodeText) || e.Data.GetDataPresent(DataFormats.Text))
            {
                var text = e.Data.GetData(DataFormats.UnicodeText) as string ?? e.Data.GetData(DataFormats.Text) as string;
                if (!string.IsNullOrWhiteSpace(text))
                {
                    _store.Record("text", text, null, null, "拖入暂存坞");
                    _onStored?.Invoke();
                }
            }

            // 拖入成功后短暂保持可见再由 Watcher 收起
            if (Content is Border b)
            {
                b.BorderBrush = (Brush)FindResource("BgWindowBorder");
                b.BorderThickness = new Thickness(1);
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Drop dock store failed");
        }
    }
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

    public void Start() => _timer.Start();

    public void Stop() => _timer.Stop();

    /// <summary>强制隐藏（如设置关闭该功能）</summary>
    public void HideDock()
    {
        if (_shown)
        {
            _dock.Hide();
            _shown = false;
        }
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
                    _dock.Show();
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
                            _dock.Hide();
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
