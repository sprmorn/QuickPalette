using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickPalette.App;

class DialogSmoke
{
    [STAThread]
    static void Main()
    {
        var app = new Application();
        // 模拟主题资源（真实 App 在主题字典里）
        var dict = new ResourceDictionary();
        dict["BgWindow"] = new SolidColorBrush(Color.FromRgb(0x2B, 0x34, 0x46));
        dict["BgWindowBorder"] = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
        dict["BgTitle"] = new SolidColorBrush(Color.FromRgb(0x22, 0x2A, 0x3A));
        dict["TextPrimary"] = new SolidColorBrush(Colors.White);
        dict["TextSecondary"] = new SolidColorBrush(Color.FromRgb(0xAA, 0xB6, 0xCC));
        dict["TextBrush"] = new SolidColorBrush(Colors.White);
        dict["InputBrush"] = new SolidColorBrush(Color.FromRgb(0x3C, 0x3C, 0x3C));
        dict["InputBorderBrush"] = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
        dict["HoverBrush"] = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
        dict["AccentBrush"] = new SolidColorBrush(Color.FromRgb(0x4C, 0x8D, 0xFF));
        dict["AccentHoverBrush"] = new SolidColorBrush(Color.FromRgb(0x3B, 0x7B, 0xE8));
        dict["CloseButtonBrush"] = new SolidColorBrush(Colors.White);
        app.Resources.MergedDictionaries.Add(dict);

        app.Startup += async (_, _) =>
        {
            try
            {
                var win = new CountdownAddWindow();
                win.Show();
                await Task.Delay(900);

                var rtb = new RenderTargetBitmap((int)win.ActualWidth, (int)win.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(win);
                var path = Path.Combine(Path.GetTempPath(), "qp_countdown_dialog2.png");
                using (var fs = File.Create(path))
                {
                    new PngBitmapEncoder { Frames = { BitmapFrame.Create(rtb) } }.Save(fs);
                }

                Console.WriteLine($"[✓] 弹窗渲染: {path}  {win.ActualWidth:0}x{win.ActualHeight:0}");
                app.Shutdown();
            }
            catch (Exception ex)
            {
                Console.WriteLine("[✗] " + ex);
                app.Shutdown();
            }
        };
        app.Run();
    }
}
