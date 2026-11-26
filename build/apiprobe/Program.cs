using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickPalette.App.Services;

class FileIconSmoke
{
    [STAThread]
    static void Main()
    {
        var exts = new[] { "报告.docx", "图.png", "手册.pdf", "备份.zip", "歌曲.mp3", "视频.mp4", "脚本.ps1", "数据.xlsx" };
        var icons = new ImageSource?[exts.Length];
        for (var i = 0; i < exts.Length; i++)
        {
            // 文件不存在 → 按扩展名猜关联图标（与索引场景一致）
            icons[i] = ShellIconCache.Get(Path.Combine(Path.GetTempPath(), "不存在的目录", exts[i]));
            Console.WriteLine($"{exts[i],-10} → {(icons[i] != null ? "图标✓" : "null（回退默认）")}");
        }

        // 拼图
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            for (var i = 0; i < icons.Length; i++)
            {
                if (icons[i] != null)
                {
                    dc.DrawImage(icons[i], new Rect(20 + i * 90, 20, 64, 64));
                }
            }
        }

        var rtb = new RenderTargetBitmap(20 + exts.Length * 90 + 20, 104, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var path = Path.Combine(Path.GetTempPath(), "qp_fileicons.png");
        using (var fs = File.Create(path))
        {
            new PngBitmapEncoder { Frames = { BitmapFrame.Create(rtb) } }.Save(fs);
        }

        Console.WriteLine("拼图: " + path);
    }
}
