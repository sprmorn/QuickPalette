namespace QuickPalette.App;

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickPalette.Infrastructure.Storage;

/// <summary>
/// 剪贴板历史面板（Alt+V）：文字/图片/文件三类历史，搜索/筛选/固定/删除；
/// 点击条目复制回剪贴板（可连贴，不自动关闭）。
/// </summary>
public partial class ClipboardHistoryWindow : Window
{
    private readonly ClipboardHistoryStore _store;

    public ClipboardHistoryWindow(ClipboardHistoryStore store)
    {
        _store = store;
        InitializeComponent();
        Refresh();
    }

    /// <summary>外部记录新条目后刷新列表</summary>
    public void Refresh()
    {
        try
        {
            var filter = SearchBox.Text.Trim();
            var items = _store.GetItems(filter.Length > 0 ? filter : null);

            // 类别筛选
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
                    Text = "暂无历史（复制内容后出现在这里）",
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
        var pin = new Button
        {
            Content = item.Pinned ? "📌" : "固定",
            Style = (Style)FindResource("MiniButtonStyle"),
            ToolTip = "固定（不被清空）",
        };
        pin.Click += (_, _) => { _store.TogglePin(item.Id); Refresh(); };
        ops.Children.Add(pin);

        var del = new Button
        {
            Content = "×",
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
            Text = (item.Source ?? "未知来源") + " · " + item.Created.ToString("MM-dd HH:mm"),
            Foreground = (Brush)FindResource("TextSecondary"),
            FontSize = 10.5,
            Margin = new Thickness(0, 2, 0, 0),
        });
        content.Children.Add(textPanel);
        row.Children.Add(content);

        // 点击整行 = 复制回剪贴板
        row.MouseLeftButtonUp += (_, _) => CopyBack(item);
        return row;
    }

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

                        Clipboard.SetFileDropList(list);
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
                        Clipboard.SetImage(bi);
                    }

                    break;
                default:
                    if (!string.IsNullOrEmpty(item.Text))
                    {
                        Clipboard.SetText(item.Text);
                    }

                    break;
            }

            CountText.Text = "已复制回剪贴板";
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Clipboard copy back failed");
            CountText.Text = "复制失败";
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
}
