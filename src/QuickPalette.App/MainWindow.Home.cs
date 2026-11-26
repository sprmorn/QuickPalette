namespace QuickPalette.App;

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using QuickPalette.App.Screenshot;
using QuickPalette.App.Services;
using QuickPalette.Domain.Models;
using QuickPalette.Infrastructure.Storage;

/// <summary>
/// 启动器首页：
/// 搜索框下方 = 已固定 → 最近文件 → 快捷动作 → 模块区（待办/倒计时/剪贴板/最近截图/常用文件夹，
/// 每项可在设置中独立开关，关闭后自动收缩）；再下方是应用列表（ResultsList）。
/// </summary>
public partial class MainWindow
{
    private PinnedStore? _pinnedStore;
    private TodoStore? _todoStore;
    private CountdownStore? _countdownStore;
    private FoldersStore? _foldersStore;
    private bool _homeWired;

    private PinnedStore Pinned => _pinnedStore ??= new PinnedStore(_repository.DataDirectory, _logger);

    private TodoStore Todos => _todoStore ??= new TodoStore(_repository.DataDirectory, _logger);

    private CountdownStore Countdowns => _countdownStore ??= new CountdownStore(_repository.DataDirectory, _logger);

    private FoldersStore Folders => _foldersStore ??= new FoldersStore(_repository.DataDirectory, _logger);

    private Settings HomeSettings => _host.GetSettings();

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

        // 横向滚动区：鼠标滚轮 → 横向平移（WPF 默认不支持）
        ModulesScroll.PreviewMouseWheel += (_, e) =>
        {
            ModulesScroll.ScrollToHorizontalOffset(ModulesScroll.HorizontalOffset - e.Delta * 0.6);
            e.Handled = true;
        };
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

    /// <summary>构建首页（每次空查询时刷新）</summary>
    private async Task BuildHomePanelAsync()
    {
        try
        {
            var settings = HomeSettings;

            var attach = BuildAttachmentBar();
            AttachHost.Children.Clear();
            if (attach != null)
            {
                AttachHost.Children.Add(attach);
            }

            // ① 已固定
            var pinned = new List<AppItem>();
            if (settings.HomeShowPinned)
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

                pinned = Pinned.GetIds()
                    .Where(byId.ContainsKey)
                    .Select(id => byId[id])
                    .Take(8)
                    .ToList();
            }

            PinnedHost.Visibility = pinned.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            PinnedList.Children.Clear();
            foreach (var app in pinned)
            {
                PinnedList.Children.Add(BuildHomeCard(app, isPinned: true));
            }

            // ② 最近文件
            RecentFilesHost.Children.Clear();
            if (settings.HomeShowRecentFiles)
            {
                BuildRecentFilesHost();
            }

            // ③ 快捷动作
            QuickActionsHost.Children.Clear();
            if (settings.HomeShowQuickActions)
            {
                BuildQuickActionsHost();
            }

            // ④ 模块区（应用模块最前）
            ModulesRow.Children.Clear();

            var appsModule = BuildAppsModule();
            if (appsModule != null)
            {
                ModulesRow.Children.Add(appsModule);
            }

            if (settings.HomeShowTodo)
            {
                ModulesRow.Children.Add(BuildTodoModule());
            }

            if (settings.HomeShowCountdown)
            {
                ModulesRow.Children.Add(BuildCountdownModule());
            }

            if (settings.HomeShowClipboard)
            {
                ModulesRow.Children.Add(BuildClipboardModule());
            }

            if (settings.HomeShowRecentShots)
            {
                var shots = BuildRecentShotsModule();
                if (shots != null)
                {
                    ModulesRow.Children.Add(shots);
                }
            }

            if (settings.HomeShowFolders)
            {
                ModulesRow.Children.Add(BuildFoldersModule());
            }

            var any = attach != null
                      || pinned.Count > 0
                      || RecentFilesHost.Children.Count > 0
                      || QuickActionsHost.Children.Count > 0
                      || ModulesRow.Children.Count > 0;

            HomePanel.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            EmptyHint.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Build home panel failed");
        }
    }

    // ─────────────── 区块构建 ───────────────

    /// <summary>② 最近文件：Windows 最近使用记录（lnk 解析），横向卡片</summary>
    private void BuildRecentFilesHost()
    {
        var files = RecentFiles.Get(6);
        if (files.Count == 0)
        {
            return;
        }

        RecentFilesHost.Children.Add(SectionTitle("最近文件"));

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var f in files)
        {
            var icon = ShellIconCache.Get(f.Path);
            var stack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (icon != null)
            {
                stack.Children.Add(new System.Windows.Controls.Image
                {
                    Source = icon,
                    Width = 16,
                    Height = 16,
                    Stretch = Stretch.Uniform,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                stack.Children.Add(new Border { Width = 6 });
            }

            stack.Children.Add(new TextBlock
            {
                Text = f.Name,
                Foreground = (Brush)FindResource("TextBrush"),
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 92,
                VerticalAlignment = VerticalAlignment.Center,
            });

            var path = f.Path;
            var card = new Border
            {
                Height = 30,
                CornerRadius = new CornerRadius(7),
                Background = new SolidColorBrush(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF)),
                Padding = new Thickness(8, 0, 8, 0),
                Margin = new Thickness(0, 0, 6, 0),
                Child = stack,
                Cursor = Cursors.Hand,
                ToolTip = path,
            };
            card.MouseLeftButtonUp += (_, _) => OpenPath(path);
            row.Children.Add(card);
        }

        var recentScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = row,
        };
        recentScroll.PreviewMouseWheel += (_, e) =>
        {
            recentScroll.ScrollToHorizontalOffset(recentScroll.HorizontalOffset - e.Delta * 0.6);
            e.Handled = true;
        };
        RecentFilesHost.Children.Add(recentScroll);
    }

    /// <summary>③ 快捷动作：截图 / 定时关机 / 置顶 / 设置（SVG 图标）</summary>
    private void BuildQuickActionsHost()
    {
        var row = new WrapPanel();
        row.Children.Add(MakeChip("nav-screenshot", "截图", () => _host.TakeScreenshot()));
        row.Children.Add(MakeChip("module-timer", "30分钟后关机", () =>
        {
            SearchBox.Text = "30分钟后关机";
            SearchBox.Focus();
        }));
        row.Children.Add(MakeChip("pin", "置顶当前窗口", () => _host.CaptureCurrentWindow()));
        row.Children.Add(MakeChip("nav-setting", "设置", () => _host.OpenSettings()));
        QuickActionsHost.Children.Add(row);
    }

    /// <summary>④ 应用模块：小图标+名称（无路径），一行 3 个横向排布（放大模块）</summary>
    private Border? BuildAppsModule()
    {
        var apps = new List<AppItem>();
        try
        {
            var byId = _appPool.GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First());
            foreach (var id in _usageStore.GetRecentIds(12))
            {
                if (byId.TryGetValue(id, out var app))
                {
                    apps.Add(app);
                }
            }

            if (apps.Count == 0)
            {
                apps.AddRange(_appPool.Take(9));
            }
        }
        catch
        {
            apps.AddRange(_appPool.Take(9));
        }

        if (apps.Count == 0)
        {
            return null;
        }

        var grid = new WrapPanel();
        foreach (var app in apps.Take(12))
        {
            var icon = GetAppIcon(app);
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (icon != null)
            {
                row.Children.Add(new System.Windows.Controls.Image
                {
                    Source = icon,
                    Width = 18,
                    Height = 18,
                    Stretch = Stretch.Uniform,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                row.Children.Add(new Border { Width = 6 });
            }

            row.Children.Add(new TextBlock
            {
                Text = app.Name,
                Foreground = (Brush)FindResource("TextBrush"),
                FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 130,
                VerticalAlignment = VerticalAlignment.Center,
            });

            var card = new Border
            {
                Width = 156,
                Height = 40,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF)),
                Padding = new Thickness(8, 0, 8, 0),
                Margin = new Thickness(0, 0, 8, 8),
                Child = row,
                Cursor = Cursors.Hand,
                ToolTip = app.Path,
            };
            var item = app;
            card.MouseLeftButtonUp += (_, _) =>
                LaunchItem(new ResultDisplayItem { AppItem = item, Name = item.Name, Path = item.Path });
            card.MouseRightButtonUp += (_, _) => ShowItemMenu(item, card);
            grid.Children.Add(card);
        }

        var body = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = grid,
        };

        return ModuleCard("nav-apps", "📦", "应用", body, width: 560, height: 120);
    }

    /// <summary>④ 待办模块</summary>
    private Border BuildTodoModule()
    {
        var body = new StackPanel();
        var items = Todos.GetItems().Take(3).ToList();
        if (items.Count == 0)
        {
            body.Children.Add(ModuleHint("暂无待办"));
        }

        foreach (var item in items)
        {
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };

            var del = new Button
            {
                Content = "×",
                Background = Brushes.Transparent,
                Foreground = (Brush)FindResource("TextDim"),
                BorderThickness = new Thickness(0),
                Width = 18,
                FontSize = 11,
                Cursor = Cursors.Hand,
                ToolTip = "删除",
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            var delId = item.Id;
            del.Click += (_, _) => { Todos.Remove(delId); _ = BuildHomePanelAsync(); };
            DockPanel.SetDock(del, Dock.Right);
            row.Children.Add(del);

            var cb = new CheckBox
            {
                Content = item.Text,
                IsChecked = item.Done,
                Foreground = (Brush)FindResource("TextBrush"),
                FontSize = 11.5,
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var id = item.Id;
            cb.Checked += (_, _) => { Todos.Toggle(id); _ = BuildHomePanelAsync(); };
            cb.Unchecked += (_, _) => { Todos.Toggle(id); _ = BuildHomePanelAsync(); };
            row.Children.Add(cb);

            body.Children.Add(row);
        }

        var input = new TextBox
        {
            Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)),
            Foreground = (Brush)FindResource("TextBrush"),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(8, 4, 8, 4),
            FontSize = 11.5,
            Margin = new Thickness(0, 6, 0, 0),
            ToolTip = "输入待办，回车添加",
        };
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(input.Text))
            {
                Todos.Add(input.Text);
                e.Handled = true;
                _ = BuildHomePanelAsync();
            }
        };
        body.Children.Add(input);

        return ModuleCard(null, "📋", "待办", body);
    }

    /// <summary>④ 倒计时模块</summary>
    private Border BuildCountdownModule()
    {
        var body = new StackPanel();
        var now = DateTime.Now;
        var items = Countdowns.GetItems()
            .Select(i => (Item: i, Days: CountdownStore.DaysUntil(i, now)))
            .Where(x => x.Days != null)
            .OrderBy(x => x.Days)
            .Take(4)
            .ToList();

        if (items.Count == 0)
        {
            body.Children.Add(ModuleHint("暂无倒计时"));
        }

        var addBtn = new Button
        {
            Content = "＋ 添加日期",
            Background = Brushes.Transparent,
            Foreground = (Brush)FindResource("AccentBrush"),
            BorderThickness = new Thickness(0),
            FontSize = 11,
            Padding = new Thickness(0, 2, 0, 2),
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        addBtn.Click += (_, _) => ShowAddCountdownDialog();
        body.Children.Add(addBtn);

        foreach (var (item, days) in items)
        {
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };

            var del = new Button
            {
                Content = "×",
                Background = Brushes.Transparent,
                Foreground = (Brush)FindResource("TextDim"),
                BorderThickness = new Thickness(0),
                Width = 18,
                FontSize = 11,
                Cursor = Cursors.Hand,
                ToolTip = "删除",
            };
            var delId = item.Id;
            del.Click += (_, _) => { Countdowns.Remove(delId); _ = BuildHomePanelAsync(); };
            DockPanel.SetDock(del, Dock.Right);
            row.Children.Add(del);

            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(new TextBlock
            {
                Text = item.Name,
                Foreground = (Brush)FindResource("TextBrush"),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
            });
            line.Children.Add(new TextBlock
            {
                Text = days == 0 ? "  今天" : $"  还有 {days} 天",
                Foreground = (Brush)FindResource("AccentBrush"),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
            });
            row.Children.Add(line);
            body.Children.Add(row);
        }

        return ModuleCard(null, "⏳", "倒计时", body);
    }

    /// <summary>自定义倒计时：名称 + 日期选择</summary>
    private void ShowAddCountdownDialog()
    {
        var win = new Window
        {
            Title = "添加倒计时",
            Width = 320,
            Height = 190,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            WindowStyle = WindowStyle.ToolWindow,
            ResizeMode = ResizeMode.NoResize,
            Background = (Brush)FindResource("BgWindow"),
        };

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = "名称", FontSize = 12, Margin = new Thickness(0, 0, 0, 4) });
        var nameBox = new TextBox { FontSize = 13, Padding = new Thickness(6, 4, 6, 4) };
        panel.Children.Add(nameBox);

        panel.Children.Add(new TextBlock { Text = "日期", FontSize = 12, Margin = new Thickness(0, 10, 0, 4) });
        var picker = new DatePicker { SelectedDate = DateTime.Today.AddDays(30) };
        panel.Children.Add(picker);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var ok = new Button { Content = "添加", Width = 72, Height = 28, Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand };
        var cancel = new Button { Content = "取消", Width = 72, Height = 28, Cursor = Cursors.Hand };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        win.Content = panel;

        ok.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(nameBox.Text) || picker.SelectedDate == null)
            {
                return;
            }

            var d = picker.SelectedDate.Value;
            Countdowns.Add(new CountdownStore.CountdownItem
            {
                Name = nameBox.Text.Trim(),
                Month = d.Month,
                Day = d.Day,
                Yearly = false,
                Year = d.Year,
            });
            win.Close();
            _ = BuildHomePanelAsync();
        };
        cancel.Click += (_, _) => win.Close();
        win.ShowDialog();
    }

    /// <summary>④ 剪贴板最近 3 条模块</summary>
    private Border BuildClipboardModule()
    {
        var body = new StackPanel();
        var history = ClipboardAttachment.GetHistory(3);
        if (history.Count == 0)
        {
            body.Children.Add(ModuleHint("复制内容后出现在这里"));
        }

        foreach (var item in history)
        {
            var text = new TextBlock
            {
                Text = "· " + item.Preview,
                Foreground = (Brush)FindResource("TextBrush"),
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 0, 2),
                Cursor = Cursors.Hand,
                ToolTip = "点击复制回剪贴板",
            };
            var value = item.IsFile ? item.Files[0] : item.Text ?? string.Empty;
            text.MouseLeftButtonUp += (_, _) =>
            {
                try
                {
                    if (item.IsFile)
                    {
                        var list = new System.Collections.Specialized.StringCollection();
                        foreach (var f in item.Files)
                        {
                            list.Add(f);
                        }

                        Clipboard.SetFileDropList(list);
                    }
                    else
                    {
                        Clipboard.SetText(value);
                    }
                }
                catch
                {
                }
            };

            // 右键：复制回 / 搜索此文本 / 删除
            var menu = new ContextMenu();
            var copyItem = new MenuItem { Header = "复制回剪贴板" };
            copyItem.Click += (_, _) =>
            {
                try
                {
                    if (item.IsFile)
                    {
                        var list = new System.Collections.Specialized.StringCollection();
                        foreach (var f in item.Files)
                        {
                            list.Add(f);
                        }

                        Clipboard.SetFileDropList(list);
                    }
                    else
                    {
                        Clipboard.SetText(value);
                    }
                }
                catch
                {
                }
            };
            menu.Items.Add(copyItem);

            var searchItem = new MenuItem { Header = "搜索此文本" };
            searchItem.Click += (_, _) =>
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    SearchBox.Text = value;
                    SearchBox.Focus();
                }
            };
            searchItem.IsEnabled = !item.IsFile;
            menu.Items.Add(searchItem);

            var deleteItem = new MenuItem { Header = "从历史删除" };
            deleteItem.Click += (_, _) =>
            {
                ClipboardAttachment.Remove(item);
                _ = BuildHomePanelAsync();
            };
            menu.Items.Add(deleteItem);

            text.ContextMenu = menu;
            body.Children.Add(text);
        }

        return ModuleCard("module-clipboard", "📋", "剪贴板", body);
    }

    /// <summary>④ 最近截图/录屏模块（读保存目录最近产物；无产物返回 null 自动收缩）</summary>
    private Border? BuildRecentShotsModule()
    {
        try
        {
            var settings = HomeSettings;
            var dirs = new List<string>();
            if (!string.IsNullOrWhiteSpace(settings.ScreenshotSaveDir) && Directory.Exists(settings.ScreenshotSaveDir))
            {
                dirs.Add(settings.ScreenshotSaveDir);
            }

            if (!string.IsNullOrWhiteSpace(settings.RecordSaveDir) && Directory.Exists(settings.RecordSaveDir))
            {
                dirs.Add(settings.RecordSaveDir);
            }

            var files = dirs
                .SelectMany(d => Directory.EnumerateFiles(d)
                    .Where(f => System.IO.Path.GetExtension(f).ToLowerInvariant() is ".png" or ".jpg" or ".mp4")
                    .Select(f => new FileInfo(f)))
                .OrderByDescending(f => f.LastWriteTime)
                .Take(3)
                .ToList();

            if (files.Count == 0)
            {
                return null;
            }

            var body = new StackPanel();
            foreach (var f in files)
            {
                var icon = ShellIconCache.Get(f.FullName);
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
                if (icon != null)
                {
                    row.Children.Add(new System.Windows.Controls.Image { Source = icon, Width = 16, Height = 16 });
                    row.Children.Add(new Border { Width = 6 });
                }

                row.Children.Add(new TextBlock
                {
                    Text = f.Name,
                    Foreground = (Brush)FindResource("TextBrush"),
                    FontSize = 11.5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 210,
                });
                var path = f.FullName;
                var c = new Border { Child = row, Cursor = Cursors.Hand, ToolTip = path };
                c.MouseLeftButtonUp += (_, _) => OpenPath(path);
                body.Children.Add(c);
            }

            return ModuleCard("nav-screenshot", "🖼", "最近截图/录屏", body);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>④ 常用文件夹模块</summary>
    private Border BuildFoldersModule()
    {
        var body = new WrapPanel();
        var folders = Folders.GetFolders().Take(6).ToList();
        if (folders.Count == 0)
        {
            body.Children.Add(ModuleHint("在设置中添加常用文件夹"));
        }

        foreach (var folder in folders)
        {
            var name = System.IO.Path.GetFileName(folder.TrimEnd('\\'));
            if (string.IsNullOrEmpty(name))
            {
                name = folder;
            }

            var chip = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(0, 0, 6, 6),
                Cursor = Cursors.Hand,
                ToolTip = folder,
                Child = new TextBlock
                {
                    Text = "📁 " + name,
                    Foreground = (Brush)FindResource("TextBrush"),
                    FontSize = 11.5,
                },
            };
            var path = folder;
            chip.MouseLeftButtonUp += (_, _) => OpenPath(path);
            body.Children.Add(chip);
        }

        return ModuleCard("usb-folder", "📁", "常用文件夹", body);
    }

    // ─────────────── 通用 UI 小件 ───────────────

    private TextBlock SectionTitle(string text) => new()
    {
        Text = text,
        FontSize = 11,
        Foreground = (Brush)FindResource("TextDim"),
        Margin = new Thickness(4, 0, 0, 6),
    };

    private TextBlock ModuleHint(string text) => new()
    {
        Text = text,
        FontSize = 11,
        Foreground = (Brush)FindResource("TextDim"),
        Margin = new Thickness(0, 2, 0, 2),
    };

    /// <summary>动作条按钮：SVG 图标 + 文字</summary>
    private Button MakeChip(string iconKey, string label, Action onClick)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var icon = SafeIcon(iconKey, 14);
        if (icon != null)
        {
            content.Children.Add(icon);
            content.Children.Add(new Border { Width = 5 });
        }

        content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });

        var b = new Button
        {
            Content = content,
            Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)),
            Foreground = (Brush)FindResource("TextBrush"),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(10, 5, 10, 5),
            FontSize = 11.5,
            Cursor = Cursors.Hand,
            Margin = new Thickness(0, 0, 6, 6),
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    /// <summary>安全取图标（键不存在返回 null，不抛异常）</summary>
    private UIElement? SafeIcon(string? key, double size)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        try
        {
            return ToolbarIcons.Create(key, size, (Brush)FindResource("TextBrush"));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>模块卡片（横向滚动区中的一格）</summary>
    private Border ModuleCard(string? iconKey, string emoji, string title, UIElement body, double width = 240, double height = 108)
    {
        var panel = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };

        var svg = SafeIcon(iconKey, 13);
        if (svg != null)
        {
            head.Children.Add(svg);
            head.Children.Add(new Border { Width = 5 });
        }
        else
        {
            head.Children.Add(new TextBlock { Text = emoji, FontSize = 11 });
            head.Children.Add(new Border { Width = 5 });
        }

        head.Children.Add(new TextBlock
        {
            Text = title,
            Foreground = (Brush)FindResource("TextDim"),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
        });
        panel.Children.Add(head);
        panel.Children.Add(body);

        return new Border
        {
            Width = width,
            Height = height,
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromArgb(0x0E, 0xFF, 0xFF, 0xFF)),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 10, 0),
            Child = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = panel,
                Background = Brushes.Transparent,
            },
        };
    }

    private void OpenPath(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            HidePalette();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Open path failed: {Path}", path);
        }
    }

    /// <summary>复制即附件条：设置开启 + 窗口内复制过内容 → 呼出即带入</summary>
    private FrameworkElement? BuildAttachmentBar()
    {
        var settings = HomeSettings;
        if (!settings.AttachmentEnabled)
        {
            return null;
        }

        var item = ClipboardAttachment.GetRecent(TimeSpan.FromSeconds(Math.Max(3, settings.AttachmentWindowSeconds)));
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

        void DefaultAction()
        {
            if (item.IsFile)
            {
                try
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.Files[0]}\"") { UseShellExecute = true });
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
            actions.Children.Add(MakeButton("直达打开", primary: true, () =>
            {
                try
                {
                    var uri = item.Link!.LaunchUri;
                    Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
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
                        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.Files[0]}\"") { UseShellExecute = true });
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

    /// <summary>首页卡片：应用图标 + 名称</summary>
    private FrameworkElement BuildHomeCard(AppItem app, bool isPinned)
    {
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
