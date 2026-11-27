namespace QuickPalette.App.Services;

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

/// <summary>
/// 资源管理器目录选择器（Ctrl+G 多窗口时弹出）：
/// 列出所有打开的资源管理器目录（z 序=最近使用在前），点击即跳转。
/// 置顶、失焦自动关闭、点击穿透无——纯轻量小卡。
/// </summary>
public class FolderJumpPicker : Window
{
    private const int WdaExcludeFromCapture = 0x11;

    public FolderJumpPicker(List<(IntPtr Hwnd, string Path)> targets, IntPtr dialogHandle)
    {
        Title = "跳转到";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true; // 关键：盖过模态"打开"对话框（非模态小窗会被它压在下面=表现为'不弹'）
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowActivated = true;

        var border = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x34, 0x46)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12),
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 20,
                Opacity = 0.5,
                ShadowDepth = 0,
            },
        };

        var panel = new StackPanel { Width = 380 };
        panel.Children.Add(new TextBlock
        {
            Text = "跳转到（多个资源管理器窗口）",
            Foreground = new SolidColorBrush(Color.FromRgb(0xAA, 0xB6, 0xCC)),
            FontSize = 11,
            Margin = new Thickness(2, 0, 0, 8),
        });

        foreach (var (_, path) in targets.Take(8))
        {
            var dirName = System.IO.Path.GetFileName(path.TrimEnd('\\'));
            if (string.IsNullOrEmpty(dirName))
            {
                dirName = path;
            }

            var row = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(11, 8, 11, 8),
                Margin = new Thickness(0, 0, 0, 6),
                Cursor = Cursors.Hand,
            };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = dirName,
                Foreground = Brushes.White,
                FontSize = 13,
                FontWeight = FontWeights.Medium,
            });
            stack.Children.Add(new TextBlock
            {
                Text = path,
                Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x99, 0xAA)),
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 0, 0),
            });
            row.Child = stack;

            var targetPath = path;
            row.MouseLeftButtonUp += (_, _) =>
            {
                // 选择器自己抢了前台，必须带对话框句柄跳转（否则取到的是选择器）
                var error = QuickPalette.App.Services.FolderJumpService.TryJump(targetPath, dialogHandle);
                if (error != null)
                {
                    MessageBox.Show(error, "文件对话框跳转", MessageBoxButton.OK, MessageBoxImage.Information);
                }

                Close();
            };
            panel.Children.Add(row);
        }

        border.Child = panel;
        Content = border;

        // 失焦不自动关闭（模态对话框会反复抢焦点→表现为'不弹'）；
        // 显式关闭：Esc / 选择条目 / 标题区右上可关
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                try
                {
                    Close();
                }
                catch
                {
                }
            }
        };
        Loaded += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            SetWindowDisplayAffinity(hwnd, WdaExcludeFromCapture); // 不污染截图

            // 居中于光标附近屏幕
            var area = SystemParameters.WorkArea;
            Left = Math.Max(area.Left, Math.Min(area.Right - ActualWidth - 12, SystemParameters.PrimaryScreenWidth / 2 - ActualWidth / 2));
            Top = Math.Max(area.Top, area.Height / 3);

            // 延迟再激活一次（防止模态对话框立刻抢回焦点）
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    Activate();
                    Focus();
                }
                catch
                {
                }
            }), System.Windows.Threading.DispatcherPriority.Input);
        };
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);
}
