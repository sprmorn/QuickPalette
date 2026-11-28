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
/// 启动器首页（用户确认布局）：
/// 搜索框 → 行2：最近文件(2/3) + 快捷工具(1/3) → 行3：应用模块(整行) + 两列模块网格
/// （待办/倒计时/剪贴板/最近截图/文件夹映射/常用文件夹，竖向滚动，各自可开关）。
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

    /// <summary>主题切换后重建首页（代码构建元素的画刷需按新主题取值）</summary>
    public void RequestHomeRefresh()
    {
        if (HomePanel.Visibility == Visibility.Visible)
        {
            _ = BuildHomePanelAsync();
        }
    }

    /// <summary>初始化首页（懒调用一次）</summary>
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

    /// <summary>构建首页（每次空查询时刷新）</summary>
    /// <summary>空态面板高度=内容高度自适应（上限 680）：消除底部留白</summary>
    private void FitHomeHeight()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(SearchBox.Text) || IsCommandMode)
            {
                return; // 查询态不干预
            }

            ModulesContainer.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            TopRowGrid.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            AttachHost.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var maxAllowed = Math.Min(680, Math.Max(MinHeight, SystemParameters.PrimaryScreenHeight * 0.75));

            // 精确校正：ScrollViewer 内容(Extent) vs 视口(Viewport)差值=留白/溢出量
            var delta = HomePanel.ExtentHeight - HomePanel.ViewportHeight;
            var old = Height;
            Height = Math.Clamp(Height + delta, MinHeight, maxAllowed);
            Serilog.Log.Information(
                "FitHomeHeight: Extent={E:F0} Viewport={V:F0} delta={D:F0} Height {O:F0}->{N:F0}（负 delta=留白被收）",
                HomePanel.ExtentHeight, HomePanel.ViewportHeight, delta, old, Height);
        }
        catch
        {
        }
    }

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

            // 行2 左：最近文件（2/3 宽，名字截断不显示全名）
            RecentFilesHost.Children.Clear();
            if (settings.HomeShowRecentFiles)
            {
                BuildRecentFilesHost();
            }

            // 行2 右：快捷工具（1/3 宽，2×2）
            QuickActionsHost.Children.Clear();
            if (settings.HomeShowQuickActions)
            {
                BuildQuickActionsHost();
            }

            // 行2 列宽按实际显示动态分配：两项都开=2:1；只开一项=占满整行；都关=隐藏
            var showRecentCol = RecentFilesHost.Children.Count > 0;
            var showQuickCol = QuickActionsHost.Children.Count > 0;
            TopRowGrid.ColumnDefinitions.Clear();
            TopRowGrid.Visibility = showRecentCol || showQuickCol ? Visibility.Visible : Visibility.Collapsed;
            if (showRecentCol && showQuickCol)
            {
                TopRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
                TopRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            }
            else if (showRecentCol || showQuickCol)
            {
                TopRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            }

            Grid.SetColumn(RecentFilesHost, 0);
            Grid.SetColumn(QuickActionsHost, showRecentCol ? 1 : 0);

            // 行3：模块区
            ModulesContainer.Children.Clear();

            var appModule = BuildAppsModule();
            if (appModule != null)
            {
                ModulesContainer.Children.Add(appModule);
            }

            var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var left = new StackPanel();
            var right = new StackPanel();
            Grid.SetColumn(left, 0);
            Grid.SetColumn(right, 1);
            grid.Children.Add(left);
            grid.Children.Add(right);

            // 瀑布列动态平衡：模块按当前高度放"矮列"（消除列高差=底部留白真身）
            var modules = new List<FrameworkElement>();
            if (settings.HomeShowTodo)
            {
                modules.Add(BuildTodoModule());
            }

            if (settings.HomeShowCountdown)
            {
                modules.Add(BuildCountdownModule());
            }

            if (settings.HomeShowClipboard)
            {
                modules.Add(BuildClipboardModule());
            }

            if (settings.HomeShowRecentShots)
            {
                var shots = BuildRecentShotsModule();
                if (shots != null)
                {
                    modules.Add(shots);
                }
            }

            if (settings.HomeShowMappedFolder)
            {
                modules.Add(BuildMappedFolderModule());
            }

            if (settings.HomeShowFolders)
            {
                modules.Add(BuildFoldersModule());
            }

            var leftH = 0.0;
            var rightH = 0.0;
            foreach (var m in modules)
            {
                m.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                var h = m.DesiredSize.Height;
                if (leftH <= rightH)
                {
                    left.Children.Add(m);
                    leftH += h;
                }
                else
                {
                    right.Children.Add(m);
                    rightH += h;
                }
            }

            if (left.Children.Count + right.Children.Count > 0)
            {
                ModulesContainer.Children.Add(grid);
            }

            var any = attach != null
                      || RecentFilesHost.Children.Count > 0
                      || QuickActionsHost.Children.Count > 0
                      || ModulesContainer.Children.Count > 0;

            HomePanel.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            EmptyHint.Visibility = any ? Visibility.Collapsed : Visibility.Visible;

            // 行分配随内容自洽：有内容→滚动区撑满（行0=*、行1=0，杜绝页脚上方空白横条）；
            // 无内容→收起滚动区、引导语居中（行0=Auto、行1=*）
            if (any)
            {
                ResultsAreaGrid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
                ResultsAreaGrid.RowDefinitions[1].Height = new GridLength(0);
            }
            else
            {
                ResultsAreaGrid.RowDefinitions[0].Height = GridLength.Auto;
                ResultsAreaGrid.RowDefinitions[1].Height = new GridLength(1, GridUnitType.Star);
                EmptyHint.Text = UiText.T("main.empty.guide");
            }

            // 面板高度自适应内容（内容不满=下方留白问题；上限 680）
            Dispatcher.BeginInvoke(new Action(FitHomeHeight), System.Windows.Threading.DispatcherPriority.Background);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Build home panel failed");
        }
    }

    // ─────────────── 行2 ───────────────

    /// <summary>最近文件（左，2/3 宽）：1.9.9 换血——只列搜索框【搜索过/点开过】的文件，
    /// 8 个两行排布（与右侧快捷工具同为两行）。</summary>
    private void BuildRecentFilesHost()
    {
        RecentFilesHost.Children.Add(SectionTitle("最近文件"));

        var files = RecentSearchFiles.Get(8);
        if (files.Count == 0)
        {
            var hint = ModuleHint("暂无搜索或打开过的文件");
            hint.MinHeight = 64; // 空态与两行内容等高（1.9.9 统一空态观感）
            hint.VerticalAlignment = VerticalAlignment.Center;
            RecentFilesHost.Children.Add(hint);
            return;
        }

        var row = new WrapPanel();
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
                FontSize = 12.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 96,
                VerticalAlignment = VerticalAlignment.Center,
            });

            var path = f.Path;
            var card = new Border
            {
                Height = 32,
                CornerRadius = new CornerRadius(8),
                Background = (Brush)FindResource("ChipBgBrush"),
                Padding = new Thickness(9, 0, 9, 0),
                Margin = new Thickness(0, 0, 8, 6),
                Child = stack,
                Cursor = Cursors.Hand,
                ToolTip = path,
            };
            card.MouseLeftButtonUp += (_, _) => OpenPath(path);
            row.Children.Add(card);
        }

        RecentFilesHost.Children.Add(row);
    }

    /// <summary>快捷工具（右，1/3 宽）：2×2</summary>
    private void BuildQuickActionsHost()
    {
        QuickActionsHost.Children.Add(SectionTitle("快捷工具"));

        var row = new WrapPanel();
        row.Children.Add(MakeChip("nav-screenshot", "截图", () =>
        {
            // 按钮截图：先隐藏主界面（快捷键截图不受影响，可截到面板本身）
            HidePalette();
            _host.TakeScreenshot();
        }));
        row.Children.Add(MakeChip("module-timer", "定时关机", () =>
        {
            SearchBox.Text = "30分钟后关机";
            SearchBox.Focus();
        }));
        row.Children.Add(MakeChip("link-cloud", "DS 搜索", () =>
        {
            try
            {
                ExitWebSearchMode();
                EnterWebSearchMode(WebSearchProviders[0]);
                SearchBox.Focus();
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "DS chip failed");
            }
        }));
        row.Children.Add(MakeChip("pin", "置顶窗口", () =>
        {
            try
            {
                WindowTopmostTool.ToggleForeground(_logger);
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Topmost chip failed");
            }
        }));
        row.Children.Add(MakeChip("nav-setting", "设置", () => _host.OpenSettings()));
        QuickActionsHost.Children.Add(row);
    }

    // ─────────────── 行3：应用模块（整行） ───────────────

    /// <summary>应用模块：固定优先 + 最近使用，4 列小卡（图标+名称无路径）。
    /// 2.0.1：byId 必须大小写不敏感——UsageStore 的键是小写化的，敏感字典会把 12 条
    /// 最近使用只配上 2 条（应用列表越用越少的总根源）。上限 12=4 列×3 行，正好填满模块。</summary>
    private Border? BuildAppsModule()
    {
        var apps = new List<AppItem>();
        try
        {
            var byId = _appPool
                .GroupBy(a => a.Id, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            // 固定优先
            foreach (var id in Pinned.GetIds())
            {
                if (byId.TryGetValue(id, out var app) && apps.All(a => a.Id != app.Id))
                {
                    apps.Add(app);
                }
            }

            // 最近使用补足（2.0.1：拉宽到 60 再过滤——usage.json 里混有【打开过的文件路径】
            // （LaunchFile 也记 usage，用于文件搜索排序），直接 Take(12) 会被文件键挤掉应用
            // =应用列表越用越少的总根源；byId 过滤天然丢弃非应用键，取满 12 个应用为止）
            foreach (var id in _usageStore.GetRecentIds(60))
            {
                if (byId.TryGetValue(id, out var app) && apps.All(a => a.Id != app.Id))
                {
                    apps.Add(app);
                    if (apps.Count >= 12)
                    {
                        break;
                    }
                }
            }

            if (apps.Count == 0)
            {
                apps.AddRange(_appPool.Take(12));
            }
        }
        catch
        {
            apps.AddRange(_appPool.Take(12));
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
                FontSize = 12.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 140,
                VerticalAlignment = VerticalAlignment.Center,
            });

            var card = new Border
            {
                Width = 192,
                Height = 40,
                CornerRadius = new CornerRadius(8),
                Background = (Brush)FindResource("ChipBgBrush"),
                Padding = new Thickness(9, 0, 9, 0),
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

        // 高度=表头20+内边距20+3行×48+余量4=188：12 张卡（4列×3行）正好填满、无截断无滚动条（2.0.1）
        return ModuleCard("nav-apps", "📦", "应用", body, width: double.NaN, height: 188);
    }

    // ─────────────── 行3：两列模块 ───────────────

    /// <summary>待办模块（记事本 SVG 图标）</summary>
    private Border BuildTodoModule()
    {
        var body = new StackPanel();
        var items = Todos.GetItems().Take(4).ToList();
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
                FontSize = 12,
                Cursor = Cursors.Hand,
                ToolTip = "删除",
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
                FontSize = 12,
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
            Background = (Brush)FindResource("ChipBgBrush"),
            Foreground = (Brush)FindResource("TextBrush"),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(8, 4, 8, 4),
            FontSize = 12.5,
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

        return ModuleCard("module-notes", "📋", "待办", body, isEmpty: items.Count == 0);
    }

    /// <summary>倒计时模块（闹钟 SVG）</summary>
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
            body.Children.Add(ModuleHint("在设置中添加倒计时"));
        }

        foreach (var (item, days) in items)
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };

            var del = new Button
            {
                Content = "×",
                Background = Brushes.Transparent,
                Foreground = (Brush)FindResource("TextDim"),
                BorderThickness = new Thickness(0),
                Width = 18,
                FontSize = 12,
                Cursor = Cursors.Hand,
                ToolTip = "删除",
            };
            var delId = item.Id;
            del.Click += (_, _) => { Countdowns.Remove(delId); _ = BuildHomePanelAsync(); };
            DockPanel.SetDock(del, Dock.Right);
            row.Children.Add(del);

            // 行：左=名称+日期，右=红色大天数（用户示意图样式）
            var line = new DockPanel { LastChildFill = true };

            var daysPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            daysPanel.Children.Add(new TextBlock
            {
                Text = days == 0 ? "今天" : days!.Value.ToString(),
                Foreground = (Brush)FindResource("DangerTextBrush"),
                FontSize = 26,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
            });
            if (days != 0)
            {
                daysPanel.Children.Add(new TextBlock
                {
                    Text = " 天",
                    Foreground = (Brush)FindResource("DangerTextBrush"),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(2, 0, 0, 4),
                });
            }

            DockPanel.SetDock(daysPanel, Dock.Right);
            line.Children.Add(daysPanel);

            var leftPanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            leftPanel.Children.Add(new TextBlock
            {
                Text = item.Name,
                Foreground = (Brush)FindResource("TextBrush"),
                FontSize = 15,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center,
            });
            leftPanel.Children.Add(new TextBlock
            {
                Text = item.Yearly ? $"{item.Month}月{item.Day}日（每年）" : $"{item.Year}年{item.Month}月{item.Day}日",
                Foreground = (Brush)FindResource("TextDim"),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 0),
            });
            line.Children.Add(leftPanel);

            row.Children.Add(line);
            body.Children.Add(row);
        }

        return ModuleCard("module-alarm", "⏳", "倒计时", body, isEmpty: items.Count == 0);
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

    /// <summary>剪贴板模块</summary>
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
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 0, 2),
                Cursor = Cursors.Hand,
                ToolTip = "点击复制回剪贴板",
            };
            var value = item.IsFile ? item.Files[0] : item.Text ?? string.Empty;
            text.MouseLeftButtonUp += (_, _) => CopyBackToClipboard(item);

            var menu = new ContextMenu();
            var copyItem = new MenuItem { Header = "复制回剪贴板" };
            copyItem.Click += (_, _) => CopyBackToClipboard(item);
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

        return ModuleCard("module-clipboard", "📋", "剪贴板", body, isEmpty: history.Count == 0);
    }

    private static void CopyBackToClipboard(ClipboardAttachmentItem item)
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
                Clipboard.SetText(item.Text ?? string.Empty);
            }
        }
        catch
        {
        }
    }

    /// <summary>最近截图/录屏模块</summary>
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
                    .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".png" or ".jpg" or ".mp4")
                    .Select(f => new FileInfo(f)))
                .OrderByDescending(f => f.LastWriteTime)
                .Take(4)
                .ToList();

            if (files.Count == 0)
            {
                var emptyBody = new StackPanel();
                emptyBody.Children.Add(ModuleHint("暂无截图或录屏"));
                return ModuleCard("nav-screenshot", "🖼", "最近截图/录屏", emptyBody, isEmpty: true);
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
                    FontSize = 12.5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 300,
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

    /// <summary>文件夹映射模块：文件夹/文件/程序混排；点击文件夹就地展开子项，点击文件打开；
    /// 内容多时模块自适应拉高（瀑布流，上限 380 内滚）。</summary>
    private Border BuildMappedFolderModule()
    {
        var body = new StackPanel();
        var folder = HomeSettings.HomeMappedFolder;

        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        var pathText = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(folder) ? "未设置文件夹（在设置中选择）" : folder,
            Foreground = (Brush)FindResource("TextDim"),
            FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 320,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = folder,
        };
        head.Children.Add(pathText);
        body.Children.Add(head);

        if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
        {
            try
            {
                AppendMappedEntries(body, new DirectoryInfo(folder), 0);
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Mapped folder read failed");
                body.Children.Add(ModuleHint("无法读取该文件夹"));
            }
        }

        // 空模块（未设置/空文件夹）：统一最小高度 + 站位提示（1.9.9）
        var emptyFolder = body.Children.Count <= 1;
        if (emptyFolder)
        {
            body.Children.Add(ModuleHint(string.IsNullOrWhiteSpace(folder) ? "在设置中选择映射文件夹" : "该文件夹暂无内容"));
        }

        return ModuleCard("module-map", "📁", "文件夹映射", body, isEmpty: emptyFolder);
    }

    /// <summary>递归列出映射文件夹条目（文件夹在前，展开的文件夹追加子项）</summary>
    private void AppendMappedEntries(StackPanel body, DirectoryInfo dir, int depth)
    {
        if (depth > 4)
        {
            return;
        }

        List<FileSystemInfo> entries;
        try
        {
            entries = dir.EnumerateFileSystemInfos()
                .OrderBy(e => e is DirectoryInfo ? 0 : 1)
                .ThenBy(e => e.Name)
                .ToList();
        }
        catch
        {
            return;
        }

        foreach (var entry in entries)
        {
            var isDir = entry is DirectoryInfo;
            var expanded = isDir && _mappedExpanded.Contains(entry.FullName);

            var icon = ShellIconCache.Get(entry.FullName);
            var stack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (depth > 0)
            {
                stack.Children.Add(new Border { Width = depth * 16 });
            }

            if (isDir)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = expanded ? "▾ " : "▸ ",
                    Foreground = (Brush)FindResource("TextDim"),
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }
            else if (depth > 0)
            {
                stack.Children.Add(new Border { Width = 16 });
            }

            if (icon != null)
            {
                stack.Children.Add(new System.Windows.Controls.Image { Source = icon, Width = 16, Height = 16 });
                stack.Children.Add(new Border { Width = 6 });
            }

            stack.Children.Add(new TextBlock
            {
                Text = entry.Name,
                Foreground = (Brush)FindResource("TextBrush"),
                FontSize = 12.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 330 - depth * 16,
            });

            var path = entry.FullName;
            var row = new Border
            {
                Child = stack,
                Cursor = Cursors.Hand,
                ToolTip = path,
                Padding = new Thickness(2, 1, 2, 1),
            };

            if (isDir)
            {
                row.MouseLeftButtonUp += (_, _) =>
                {
                    if (!_mappedExpanded.Add(path))
                    {
                        _mappedExpanded.Remove(path);
                    }

                    _ = BuildHomePanelAsync();
                };
                row.MouseRightButtonUp += (_, _) => OpenPath(path);
            }
            else
            {
                row.MouseLeftButtonUp += (_, _) => OpenPath(path);
            }

            body.Children.Add(row);

            if (expanded)
            {
                AppendMappedEntries(body, (DirectoryInfo)entry, depth + 1);
            }
        }
    }

    private readonly HashSet<string> _mappedExpanded = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>常用文件夹模块（可在设置中增删）</summary>
    private Border BuildFoldersModule()
    {
        var body = new StackPanel();
        var folders = Folders.GetFolders();
        if (folders.Count == 0)
        {
            body.Children.Add(ModuleHint("在设置中添加常用文件夹"));
            return ModuleCard("usb-folder", "📁", "常用文件夹", body, isEmpty: true);
        }

        var wrap = new WrapPanel();
        foreach (var folder in folders.Take(8))
        {
            var name = Path.GetFileName(folder.TrimEnd('\\'));
            if (string.IsNullOrEmpty(name))
            {
                name = folder;
            }

            var chip = new Border
            {
                Background = (Brush)FindResource("ChipBgBrush"),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(9, 5, 9, 5),
                Margin = new Thickness(0, 0, 6, 6),
                Cursor = Cursors.Hand,
                ToolTip = folder,
                Child = new TextBlock
                {
                    Text = "📁 " + name,
                    Foreground = (Brush)FindResource("TextBrush"),
                    FontSize = 12.5,
                },
            };
            var path = folder;
            chip.MouseLeftButtonUp += (_, _) => OpenPath(path);

            var menu = new ContextMenu();
            var removeItem = new MenuItem { Header = "从常用文件夹移除" };
            removeItem.Click += (_, _) =>
            {
                Folders.Remove(path);
                Folders.Save();
                _ = BuildHomePanelAsync();
            };
            menu.Items.Add(removeItem);
            chip.ContextMenu = menu;
            wrap.Children.Add(chip);
        }

        body.Children.Add(wrap);
        return ModuleCard("usb-folder", "📁", "常用文件夹", body);
    }

    // ─────────────── 通用 UI 小件 ───────────────

    private TextBlock SectionTitle(string text) => new()
    {
        Text = text,
        FontSize = 12,
        Foreground = (Brush)FindResource("TextDim"),
        Margin = new Thickness(4, 0, 0, 6),
    };

    private TextBlock ModuleHint(string text) => new()
    {
        Text = text,
        FontSize = 12,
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
            Background = (Brush)FindResource("ChipBgBrush"),
            Foreground = (Brush)FindResource("TextBrush"),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(10, 5, 10, 5),
            FontSize = 12.5,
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

    /// <summary>模块卡片（瀑布流：高度随内容自适应，上限 380 后卡内滚动）</summary>
    /// <summary>模块统一滚动位置记忆（1.9.9）：重建首页（展开文件夹/勾待办等）后恢复各模块
    /// 内部滚动条位置——根治"点靠下的文件夹展开，列表跳到顶部"的体验问题。</summary>
    private static readonly Dictionary<string, double> _moduleScrollMemory = new();

    private Border ModuleCard(string? iconKey, string emoji, string title, UIElement body, double width = double.NaN, double height = double.NaN, bool isEmpty = false)
    {
        var panel = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };

        var svg = SafeIcon(iconKey, 14);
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
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        });
        panel.Children.Add(head);
        panel.Children.Add(body);

        var scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = panel,
            Background = Brushes.Transparent,
        };

        // 滚动记忆：位置随重建恢复（标题为键）
        scroller.ScrollChanged += (_, e) =>
        {
            if (e.VerticalChange != 0)
            {
                _moduleScrollMemory[title] = scroller.VerticalOffset;
            }
        };
        scroller.Loaded += (_, _) =>
        {
            if (_moduleScrollMemory.TryGetValue(title, out var offset) && offset > 0)
            {
                scroller.ScrollToVerticalOffset(offset);
            }
        };

        var card = new Border
        {
            Width = width,
            Height = height,
            MaxHeight = 380,
            CornerRadius = new CornerRadius(12),
            Background = (Brush)FindResource("CardBgBrush"),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 10, 10),
            Child = scroller,
        };
        if (isEmpty)
        {
            card.MinHeight = 104; // 空模块统一最小高度（1.9.9）：不瘪成一条（注意 MinHeight 不接受 NaN）
        }

        return card;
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
                    : (Brush)FindResource("ChipBgBrush"),
                Foreground = primary
                    ? (Brush)FindResource("AccentBrush")
                    : (Brush)FindResource("TextBrush"),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(9, 4, 9, 4),
                FontSize = 12,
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
                ? Path.GetFileNameWithoutExtension(item.Files[0])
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
            Background = (Brush)FindResource("CardBgBrush"),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 8, 8, 8),
            Child = row,
        };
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
                if (File.Exists(app.Path))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{app.Path}\"") { UseShellExecute = true });
                }
                else if (Directory.Exists(app.Path))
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
