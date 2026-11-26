namespace QuickPalette.App;

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using QuickPalette.App.Services;
using QuickPalette.Domain.Models;
using QuickPalette.Infrastructure.Storage;

/// <summary>
/// 启动器首页：空查询时显示「已固定 + 最近使用」（Pane 式首页，视觉随主题）。
/// 卡片点击启动；右键 / Ctrl+K 打开菜单（固定、打开所在位置、管理员运行）。
/// </summary>
public partial class MainWindow
{
    private PinnedStore? _pinnedStore;
    private bool _homeWired;

    private PinnedStore Pinned => _pinnedStore ??= new PinnedStore(_repository.DataDirectory, _logger);

    /// <summary>初始化首页（构造函数尾部调用一次）</summary>
    private void InitializeHome()
    {
        if (_homeWired)
        {
            return;
        }

        _homeWired = true;
        SearchBox.PreviewKeyDown += Home_PreviewKeyDown;
        SearchBox.PreviewKeyDown += QueryActions_PreviewKeyDown;
    }

    /// <summary>Ctrl+K：对结果列表选中项弹出操作菜单</summary>
    private void Home_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.K && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            if (SelectedResult() is { } item)
            {
                var app = item.AppItem;
                if (app != null)
                {
                    ShowItemMenu(app, SearchBox);
                    e.Handled = true;
                }
            }
        }
    }

    /// <summary>构建首页卡片（每次空查询时刷新）</summary>
    private async Task BuildHomePanelAsync()
    {
        try
        {
            var apps = await _repository.GetAllAsync();
            var byId = new Dictionary<string, AppItem>(StringComparer.OrdinalIgnoreCase);
            foreach (var app in apps)
            {
                if (!string.IsNullOrWhiteSpace(app.Id))
                {
                    byId[app.Id] = app;
                }
            }

            var pinnedIds = Pinned.GetIds();
            var pinned = pinnedIds
                .Where(byId.ContainsKey)
                .Select(id => byId[id])
                .ToList();

            var recent = _usageStore.GetRecentIds(12)
                .Where(byId.ContainsKey)
                .Where(id => !pinnedIds.Contains(id))
                .Select(id => byId[id])
                .Take(8)
                .ToList();

            PinnedList.Children.Clear();
            foreach (var app in pinned)
            {
                PinnedList.Children.Add(BuildHomeCard(app, isPinned: true));
            }

            RecentList.Children.Clear();
            foreach (var app in recent)
            {
                RecentList.Children.Add(BuildHomeCard(app, isPinned: false));
            }

            PinnedTitle.Visibility = pinned.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            RecentTitle.Visibility = recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            var attach = BuildAttachmentBar();
            AttachHost.Children.Clear();
            if (attach != null)
            {
                AttachHost.Children.Add(attach);
            }

            var any = pinned.Count + recent.Count > 0 || attach != null;
            HomePanel.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            if (any)
            {
                EmptyHint.Visibility = Visibility.Collapsed;
            }
            else
            {
                // 无内容：退回引导语
                EmptyHint.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Build home panel failed");
        }
    }

    /// <summary>复制即附件条：10 秒内复制过内容 → 呼出即带入（Pane 式）</summary>
    private FrameworkElement? BuildAttachmentBar()
    {
        var item = ClipboardAttachment.GetRecent(TimeSpan.FromSeconds(10));
        if (item == null)
        {
            return null;
        }

        var preview = new TextBlock
        {
            Text = "📋 " + item.Preview,
            Foreground = (Brush)FindResource("TextBrush"),
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            MaxWidth = 320,
        };

        // 默认动作：文本→填入搜索框；文件→打开所在位置
        void DefaultAction()
        {
            if (item.IsFile)
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                        "explorer.exe", $"/select,\"{item.Files[0]}\"") { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    _logger.Warning(ex, "Open attachment location failed");
                }
            }
            else
            {
                SearchBox.Text = item.Text ?? string.Empty;
                SearchBox.Focus();
            }
        }

        preview.MouseLeftButtonUp += (_, _) => DefaultAction();

        // 动作行：链接→直达打开；文本/文件→本地搜索 + 网络搜索（DeepSeek/百度/抖音）
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        UIElement MakeButton(string label, bool primary, Action onClick)
        {
            var b = new Button
            {
                Content = label,
                Background = primary
                    ? new SolidColorBrush(Color.FromArgb(0x44, 0x4C, 0x8D, 0xFF))
                    : new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)),
                Foreground = primary
                    ? (Brush)FindResource("AccentBrush")
                    : (Brush)FindResource("TextBrush"),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(9, 4, 9, 4),
                FontSize = 11,
                Cursor = Cursors.Hand,
                Margin = new Thickness(6, 0, 0, 0),
            };
            b.Click += (_, _) => onClick();
            return b;
        }

        if (item.IsLink)
        {
            // 链接类：直达打开（链接助手智能直跳）+ 浏览器搜索
            actions.Children.Add(MakeButton("直达打开", primary: true, () =>
            {
                try
                {
                    var uri = item.Link!.LaunchUri;
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    _logger.Warning(ex, "Open attachment link failed");
                }
            }));
            actions.Children.Add(MakeButton("网页搜索", primary: false, () => LaunchWebSearch(WebSearchProviders[0], item.Text ?? string.Empty)));
        }
        else
        {
            var keyword = item.IsFile
                ? System.IO.Path.GetFileNameWithoutExtension(item.Files[0])
                : item.Text ?? string.Empty;

            actions.Children.Add(MakeButton("本地搜索", primary: true, () =>
            {
                SearchBox.Text = keyword;
                SearchBox.Focus();
            }));
            actions.Children.Add(MakeButton("DeepSeek", primary: false, () => LaunchWebSearch(WebSearchProviders[0], keyword)));
            actions.Children.Add(MakeButton("百度", primary: false, () => LaunchWebSearch(WebSearchProviders[1], keyword)));
            actions.Children.Add(MakeButton("抖音", primary: false, () => LaunchWebSearch(WebSearchProviders[2], keyword)));

            if (item.IsFile)
            {
                actions.Children.Add(MakeButton("打开所在位置", primary: false, () =>
                {
                    try
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                            "explorer.exe", $"/select,\"{item.Files[0]}\"") { UseShellExecute = true });
                    }
                    catch (Exception ex)
                    {
                        _logger.Warning(ex, "Open attachment location failed");
                    }
                }));
            }
        }

        var dismiss = new Button
        {
            Content = "×",
            Background = Brushes.Transparent,
            Foreground = (Brush)FindResource("TextDim"),
            BorderThickness = new Thickness(0),
            Width = 22,
            FontSize = 12,
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
        };
        dismiss.Click += (_, _) =>
        {
            ClipboardAttachment.Dismiss();
            AttachHost.Children.Clear();
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(preview);
        row.Children.Add(actions);
        row.Children.Add(dismiss);

        return new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 8, 8, 8),
            Child = row,
        };
    }

    /// <summary>首页卡片：应用图标 + 名称（+ 图钉标记）</summary>
    private FrameworkElement BuildHomeCard(AppItem app, bool isPinned)
    {
        // 真实图标（提取失败回退首字徽标）
        UIElement badge;
        var icon = GetAppIcon(app);
        if (icon != null)
        {
            badge = new System.Windows.Controls.Image
            {
                Source = icon,
                Width = 32,
                Height = 32,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }
        else
        {
            badge = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush(Color.FromArgb(0x33, 0x4C, 0x8D, 0xFF)),
                Child = new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(app.Name) ? "?" : app.Name.Trim().Substring(0, 1).ToUpperInvariant(),
                    Foreground = (Brush)FindResource("AccentBrush"),
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 16,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
        }

        var name = new TextBlock
        {
            Text = app.Name,
            Foreground = (Brush)FindResource("TextBrush"),
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(badge);
        row.Children.Add(new Border { Width = 9 });
        row.Children.Add(name);
        if (isPinned)
        {
            row.Children.Add(new TextBlock
            {
                Text = "📌",
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
            });
        }

        var card = new Border
        {
            Width = 150,
            Height = 52,
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)),
            Margin = new Thickness(3),
            Padding = new Thickness(10, 0, 8, 0),
            Child = row,
            Cursor = Cursors.Hand,
        };

        card.MouseLeftButtonUp += (_, _) =>
        {
            var item = new ResultDisplayItem { AppItem = app, Name = app.Name, Path = app.Path };
            LaunchItem(item);
        };
        card.MouseRightButtonUp += (_, _) => ShowItemMenu(app, card);
        return card;
    }

    /// <summary>卡片/结果项右键菜单：固定 · 打开所在位置 · 管理员运行</summary>
    private void ShowItemMenu(AppItem app, UIElement placement)
    {
        var menu = new ContextMenu { PlacementTarget = placement };

        var pin = new MenuItem { Header = Pinned.IsPinned(app.Id) ? "取消固定" : "固定到首页" };
        pin.Click += (_, _) =>
        {
            Pinned.Toggle(app.Id);
            Pinned.Save();
            _ = BuildHomePanelAsync();
        };
        menu.Items.Add(pin);

        var loc = new MenuItem { Header = "打开所在位置" };
        loc.Click += (_, _) =>
        {
            try
            {
                if (System.IO.File.Exists(app.Path))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{app.Path}\"") { UseShellExecute = true });
                }
                else if (System.IO.Directory.Exists(app.Path))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", app.Path) { UseShellExecute = true });
                }
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Open location failed");
            }
        };
        menu.Items.Add(loc);

        var admin = new MenuItem { Header = "以管理员身份运行" };
        admin.Click += (_, _) =>
        {
            var item = new ResultDisplayItem { AppItem = app, Name = app.Name, Path = app.Path };
            LaunchItem(item, runAsAdmin: true);
        };
        menu.Items.Add(admin);

        menu.IsOpen = true;
    }
}
