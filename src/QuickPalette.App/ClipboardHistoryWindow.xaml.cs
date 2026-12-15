namespace QuickPalette.App;

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickPalette.Infrastructure.Storage;

/// <summary>
/// 剪贴板中转站（Alt+V）：
/// · 点击条目 = **直接粘贴到呼出前的原窗口**（复制→目标前台→Ctrl+V）
/// · 失焦自动关闭；左上角 📌 钉住后失焦不关；标题栏可拖动
/// · 支持拖文件入面板存为中转条目；右键：复制/打开/打开路径/固定/删除
/// · AI 助手启用时，文字条目显示 AI 按钮（总结 / 翻译 / 改写）；只处理用户点选的单条
/// </summary>
public partial class ClipboardHistoryWindow : Window
{
    private readonly ClipboardHistoryStore _store;
    private readonly Action<string>? _aiRequested;
    private readonly IntPtr _targetHwnd;
    private bool _pinned;

    public ClipboardHistoryWindow(ClipboardHistoryStore store, Action<string>? aiRequested = null)
    {
        _store = store;
        _aiRequested = aiRequested;

        // 目标窗口 = 呼出前的前台窗口（热键触发时前台即用户正用的窗口）
        _targetHwnd = GetForegroundWindow();

        InitializeComponent();

        // 普通窗 + WindowChrome 圆角（透明窗与拖放机制不兼容——实测拖入收不到）

        // SVG 图标（替换 Emoji）：钉住/关闭
        PinButton.Content = Screenshot.ToolbarIcons.Create("ui-pin", 15, (Brush)FindResource("TextSecondary"));
        CloseIconButton.Content = Screenshot.ToolbarIcons.Create("ui-close", 13, (Brush)FindResource("CloseButtonBrush"));

                System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
        {
            CornerRadius = new CornerRadius(0),
            GlassFrameThickness = new Thickness(-1),
            ResizeBorderThickness = new Thickness(0),
            CaptionHeight = 0,
        });
// Pane 影子窗（Win11）
        if (Environment.OSVersion.Version.Build >= 22000) // 隔离实验：临时禁用影子窗
        {
            _glassShadow = new Services.GlassShadowWindow(this);
            _glassShadow.Show();
        }

        Refresh();
    }

    private Services.GlassShadowWindow? _glassShadow;

    /// <summary>外部记录新条目后刷新列表</summary>
    public void Refresh()
    {
        try
        {
            var filter = SearchBox.Text.Trim();
            var items = _store.GetItems(filter.Length > 0 ? filter : null);

            items = items.Where(i =>
                (i.Kind == "text" && FilterText.IsChecked == true) ||
                (i.Kind == "image" && FilterImage.IsChecked == true) ||
                (i.Kind == "files" && FilterFiles.IsChecked == true)).ToList();

            CountText.Text = $"共 {items.Count} 条";

            ListHost.Children.Clear();
            foreach (var item in items.Take(60))
            {
                ListHost.Children.Add(BuildRow(item));
            }

            if (ListHost.Children.Count == 0)
            {
                ListHost.Children.Add(new TextBlock
                {
                    Text = "暂无内容（复制内容或拖文件进来）",
                    Foreground = (Brush)FindResource("TextSecondary"),
                    FontSize = 12,
                    Margin = new Thickness(6, 20, 6, 0),
                    HorizontalAlignment = HorizontalAlignment.Center,
                });
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Clipboard history refresh failed");
        }
    }

    private FrameworkElement BuildRow(ClipboardHistoryStore.ClipboardItem item)
    {
        var row = new DockPanel
        {
            Background = (Brush)FindResource("CardBgBrush"),
            LastChildFill = true,
            Margin = new Thickness(0, 0, 0, 6),
        };

        // 右：操作按钮
        var ops = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };

        // 一键复制（2.3.0）：点击即 CopyBack 到剪贴板，不再需要右键
        var copyBtn = new Button
        {
            Content = Screenshot.ToolbarIcons.Create("ui-copy", 12, (Brush)FindResource("TextSecondary")),
            Style = (Style)FindResource("MiniButtonStyle"),
            ToolTip = "复制到剪贴板",
        };
        copyBtn.Click += (_, _) => CopyBack(item);
        ops.Children.Add(copyBtn);

        var hasClipboardAi = _aiRequested != null && item.Kind == "text" && !string.IsNullOrWhiteSpace(item.Text);
        if (hasClipboardAi)
        {
            var aiBtn = new Button
            {
                Content = Screenshot.ToolbarIcons.Create("nav-ai", 12, (Brush)FindResource("TextSecondary")),
                Style = (Style)FindResource("MiniButtonStyle"),
                ToolTip = "AI 处理（总结 / 翻译 / 改写）",
            };
            aiBtn.Click += (_, _) => _aiRequested!(item.Text!);
            ops.Children.Add(aiBtn);
        }

        var pin = new Button
        {
            Content = Screenshot.ToolbarIcons.Create("ui-pin", 12, (Brush)FindResource("TextSecondary")),
            Style = (Style)FindResource("MiniButtonStyle"),
            ToolTip = "固定（不被清空）",
        };
        pin.Click += (_, _) => { _store.TogglePin(item.Id); Refresh(); };
        ops.Children.Add(pin);

        var del = new Button
        {
            Content = Screenshot.ToolbarIcons.Create("ui-close", 11, (Brush)FindResource("TextSecondary")),
            Style = (Style)FindResource("MiniButtonStyle"),
            Width = 26,
            ToolTip = "删除",
        };
        del.Click += (_, _) => { _store.Remove(item.Id); Refresh(); };
        ops.Children.Add(del);
        DockPanel.SetDock(ops, Dock.Right);
        row.Children.Add(ops);

        // 左：缩略图/图标 + 文本
        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        if (item.Kind == "image")
        {
            var imgPath = _store.GetImagePath(item);
            if (File.Exists(imgPath))
            {
                try
                {
                    var bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.UriSource = new Uri(imgPath);
                    bi.DecodePixelWidth = 64;
                    bi.EndInit();
                    bi.Freeze();
                    content.Children.Add(new System.Windows.Controls.Image
                    {
                        Source = bi,
                        Width = 56,
                        Height = 38,
                        Stretch = Stretch.UniformToFill,
                        VerticalAlignment = VerticalAlignment.Center,
                    });
                }
                catch
                {
                }
            }
        }
        else if (item.Kind == "files")
        {
            var icon = Services.ShellIconCache.Get(item.Files.FirstOrDefault());
            if (icon != null)
            {
                content.Children.Add(new System.Windows.Controls.Image { Source = icon, Width = 22, Height = 22 });
            }
        }

        if (content.Children.Count > 0)
        {
            content.Children.Add(new Border { Width = 8 });
        }

        var textPanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 6, 0, 6) };
        var preview = item.Kind switch
        {
            "files" => string.Join("；", item.Files.Select(Path.GetFileName)),
            "image" => "图片",
            _ => item.Text ?? string.Empty,
        };
        preview = preview.Replace("\r", " ").Replace("\n", " ");
        textPanel.Children.Add(new TextBlock
        {
            Text = preview.Length > 60 ? preview[..57] + "…" : preview,
            Foreground = (Brush)FindResource("TextBrush"),
            FontSize = 12.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 270,
        });
        textPanel.Children.Add(new TextBlock
        {
            Text = (item.Source ?? "手动添加") + " · " + item.Created.ToString("MM-dd HH:mm"),
            Foreground = (Brush)FindResource("TextSecondary"),
            FontSize = 10.5,
            Margin = new Thickness(0, 2, 0, 0),
        });
        content.Children.Add(textPanel);
        row.Children.Add(content);

        // 左键 = 直接粘贴到原窗口
        row.MouseLeftButtonUp += (_, _) => PasteToTarget(item);

        // 右键 = 更多操作
        var menu = new ContextMenu();
        var paste = new MenuItem { Header = "粘贴到原窗口" };
        paste.Click += (_, _) => PasteToTarget(item);
        menu.Items.Add(paste);

        var copy = new MenuItem { Header = "仅复制到剪贴板" };
        copy.Click += (_, _) => CopyBack(item);
        menu.Items.Add(copy);

        if (hasClipboardAi)
        {
            var aiItem = new MenuItem { Header = "AI 处理…" };
            aiItem.Click += (_, _) => _aiRequested!(item.Text!);
            menu.Items.Add(aiItem);
        }

        if (item.Kind == "files" && item.Files.Count > 0)
        {
            var open = new MenuItem { Header = "打开" };
            open.Click += (_, _) => OpenPath(item.Files[0]);
            menu.Items.Add(open);

            var loc = new MenuItem { Header = "打开所在位置" };
            loc.Click += (_, _) =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.Files[0]}\"") { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    Serilog.Log.Warning(ex, "Open location failed");
                }
            };
            menu.Items.Add(loc);
        }

        var pinItem = new MenuItem { Header = item.Pinned ? "取消固定" : "固定" };
        pinItem.Click += (_, _) => { _store.TogglePin(item.Id); Refresh(); };
        menu.Items.Add(pinItem);

        var delItem = new MenuItem { Header = "删除" };
        delItem.Click += (_, _) => { _store.Remove(item.Id); Refresh(); };
        menu.Items.Add(delItem);

        row.ContextMenu = menu;
        return row;
    }

    /// <summary>内容→剪贴板→目标窗口前台→Ctrl+V（面板未钉住则关闭）</summary>
    private void PasteToTarget(ClipboardHistoryStore.ClipboardItem item)
    {
        CopyBack(item);
        try
        {
            if (_targetHwnd != IntPtr.Zero && IsWindow(_targetHwnd))
            {
                SetForegroundWindow(_targetHwnd);
                Thread.Sleep(80); // 等目标窗口获得焦点
                keybd_event(0x11, 0, 0, 0); // Ctrl down
                keybd_event(0x56, 0, 0, 0); // V down
                keybd_event(0x56, 0, 2, 0); // V up
                keybd_event(0x11, 0, 2, 0); // Ctrl up
            }

            if (!_pinned)
            {
                Close();
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Paste to target failed");
        }
    }

    /// <summary>内容放回剪贴板</summary>
    private void CopyBack(ClipboardHistoryStore.ClipboardItem item)
    {
        try
        {
            switch (item.Kind)
            {
                case "files":
                    if (item.Files.Count > 0)
                    {
                        var list = new System.Collections.Specialized.StringCollection();
                        foreach (var f in item.Files)
                        {
                            list.Add(f);
                        }

                        Services.ClipboardWriteGuard.Suppress(); Clipboard.SetFileDropList(list);
                    }

                    break;
                case "image":
                    var imgPath = _store.GetImagePath(item);
                    if (File.Exists(imgPath))
                    {
                        var bi = new BitmapImage();
                        bi.BeginInit();
                        bi.CacheOption = BitmapCacheOption.OnLoad;
                        bi.UriSource = new Uri(imgPath);
                        bi.EndInit();
                        bi.Freeze();
                        Services.ClipboardWriteGuard.Suppress(); Clipboard.SetImage(bi);
                    }

                    break;
                default:
                    if (!string.IsNullOrEmpty(item.Text))
                    {
                        Services.ClipboardWriteGuard.Suppress(); Clipboard.SetText(item.Text);
                    }

                    break;
            }

            CountText.Text = "已粘贴";
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Clipboard copy back failed");
            CountText.Text = "粘贴失败";
        }
    }

    /// <summary>拖文件入面板 → 存为中转条目</summary>
    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        try
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                _store.Record("files", null, files.ToList(), null, "拖入中转站");
                Refresh();
            }
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Drop into clipboard history failed");
        }
    }

    /// <summary>钉住开关（钉住后失焦不关闭）</summary>
    private void Pin_Click(object sender, RoutedEventArgs e)
    {
        _pinned = !_pinned;
        PinButton.Opacity = _pinned ? 1.0 : 0.55;
        ToolTip = _pinned ? "已钉住（点击面板外不关闭）" : "钉住（钉住后点击面板外不关闭）";
    }

    /// <summary>失焦自动关闭（搜索框同逻辑）；钉住时保留</summary>
    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (!_pinned)
        {
            Close();
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ListHost != null)
        {
            Refresh();
        }
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (ListHost != null)
        {
            Refresh();
        }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        _store.ClearUnpinned();
        Refresh();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
        }
    }

    private void OpenPath(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Open path failed");
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, nuint dwExtraInfo);
}
