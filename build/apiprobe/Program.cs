using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickPalette.App;
using QuickPalette.Infrastructure.Storage;

class ClipboardHistorySmoke
{
    [STAThread]
    static void Main()
    {
        var dir = Path.Combine(Path.GetTempPath(), "qp-clip-smoke");
        Directory.CreateDirectory(dir);

        var store = new ClipboardHistoryStore(dir);
        store.Record("text", "这是复制的文字内容", null, null, "notepad.exe");
        store.Record("files", null, new List<string> { @"D:\测试\报告.docx", @"D:\测试\图.png" }, null, "explorer.exe");
        byte[] img;
        {
            var wb = new WriteableBitmap(64, 64, 96, 96, PixelFormats.Bgra32, null);
            var px = new byte[64 * 64 * 4];
            for (var i = 0; i < px.Length; i += 4) { px[i] = 255; px[i + 1] = 100; px[i + 2] = 50; px[i + 3] = 255; }
            wb.WritePixels(new Int32Rect(0, 0, 64, 64), px, 64 * 4, 0);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(wb));
            using var ms = new MemoryStream();
            enc.Save(ms);
            img = ms.ToArray();
        }

        store.Record("image", null, null, img, "mspaint.exe");
        Console.WriteLine($"[✓] 记录 3 条 → GetItems={store.GetItems().Count}（期望 3）");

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
                var win = new ClipboardHistoryWindow(store);
                win.Show();
                await Task.Delay(900);
                var rtb = new RenderTargetBitmap((int)win.ActualWidth, (int)win.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(win);
                var path = Path.Combine(Path.GetTempPath(), "qp_clip_history.png");
                using (var fs = File.Create(path))
                {
                    new PngBitmapEncoder { Frames = { BitmapFrame.Create(rtb) } }.Save(fs);
                }

                Console.WriteLine($"[✓] 面板渲染: {path}");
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
