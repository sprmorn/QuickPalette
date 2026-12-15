namespace QuickPalette.App;

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

/// <summary>
/// P0-5 动作条：任意查询词上方一排网络搜索动作（DeepSeek/百度/抖音/B站），
/// Alt+数字直达（1~4），复用 WebSearchProviders。
/// </summary>
public partial class MainWindow
{
    private void BuildQueryActions(string query)
    {
        QueryActions.Children.Clear();

        if (string.IsNullOrWhiteSpace(query) || IsCommandMode || _webSearch != null || !HomeSettings.QueryActionsEnabled)
        {
            QueryActions.Visibility = Visibility.Collapsed;
            return;
        }

        for (var i = 0; i < WebSearchProviders.Length && i < 4; i++)
        {
            var provider = WebSearchProviders[i];
            var key = i + 1;

            var b = new Button
            {
                Content = $"{key}  {provider.Label}",
                Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)),
                Foreground = (Brush)FindResource("TextSecondary"),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 4, 10, 4),
                FontSize = 11,
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 6, 0),
            };
            b.Click += (_, _) => LaunchWebSearch(provider, query);
            QueryActions.Children.Add(b);
        }

        if (_host.IsAiEnabled())
        {
            var aiButton = new Button
            {
                Content = "AI 提问",
                Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)),
                Foreground = (Brush)FindResource("TextSecondary"),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 4, 10, 4),
                FontSize = 11,
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 6, 0),
                ToolTip = "向 AI 提问：可携带当前剪贴板 / 前台应用 / 最近 OCR（发送前可取消勾选）",
            };
            aiButton.Click += (_, _) => _host.OpenAiContext(query);
            QueryActions.Children.Add(aiButton);

            var fileButton = new Button
            {
                Content = "AI 找文件",
                Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)),
                Foreground = (Brush)FindResource("TextSecondary"),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 4, 10, 4),
                FontSize = 11,
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 6, 0),
                ToolTip = "用自然语言找文件：只按文件名/类型/修改时间/目录筛选，不读文件内容",
            };
            fileButton.Click += (_, _) => _host.OpenAiFileSearch(query);
            QueryActions.Children.Add(fileButton);
        }

        QueryActions.Visibility = Visibility.Visible;
    }

    /// <summary>Alt+数字：1~4 直达网络搜索（挂到 SearchBox 键盘链）</summary>
    private void QueryActions_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != ModifierKeys.Alt || string.IsNullOrWhiteSpace(SearchBox.Text))
        {
            return;
        }

        var index = e.Key switch
        {
            Key.D1 or Key.NumPad1 => 0,
            Key.D2 or Key.NumPad2 => 1,
            Key.D3 or Key.NumPad3 => 2,
            Key.D4 or Key.NumPad4 => 3,
            _ => -1,
        };

        if (index >= 0 && index < WebSearchProviders.Length && !IsCommandMode && _webSearch == null)
        {
            LaunchWebSearch(WebSearchProviders[index], SearchBox.Text);
            e.Handled = true;
        }
    }
}
