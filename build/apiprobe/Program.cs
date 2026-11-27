using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickPalette.App;
using QuickPalette.App.Services;
using QuickPalette.Infrastructure.Storage;

class SuperStationSmoke
{
    [STAThread]
    static void Main()
    {
        // ① 防重复守卫语义
        ClipboardWriteGuard.Suppress();
        var consumed = ClipboardWriteGuard.Consume();
        Console.WriteLine(consumed ? "[✓] 自写守卫：Suppress→Consume=true" : "[✗] 守卫失效");

        var dir = Path.Combine(Path.GetTempPath(), "qp-clip-smoke3");
        Directory.CreateDirectory(dir);
        var store = new ClipboardHistoryStore(dir);
        store.Record("text", "超级中转窗测试条目", null, null, "notepad.exe");
        store.Record("files", null, new List<string> { @"D:\测试\发我.zip" }, null, "explorer.exe");

        var app = new Application();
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
        dict["CardBgBrush"] = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
        dict["ChipBgBrush"] = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
        app.Resources.MergedDictionaries.Add(dict);

        app.Startup += async (_, _) =>
        {
            try
            {
                // ② 超级中转窗
                var win = new ClipboardHistoryWindow(store);
                win.Show();
                await Task.Delay(600);
                Shot(win, "qp_super_station.png");

                // ③ 拖拽暂存坞
                var dock = new DropDockWindow(store, null);
                dock.Show();
                await Task.Delay(400);
                Shot(dock, "qp_drop_dock.png");

                Console.WriteLine("[✓] 渲染完成");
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

    static void Shot(Window win, string name)
    {
        var rtb = new RenderTargetBitmap((int)win.ActualWidth, (int)win.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(win);
        var path = Path.Combine(Path.GetTempPath(), name);
        using var fs = File.Create(path);
        new PngBitmapEncoder { Frames = { BitmapFrame.Create(rtb) } }.Save(fs);
        Console.WriteLine($"[✓] {name}");
    }
}
