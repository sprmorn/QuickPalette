using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickPalette.App.Services;

class ExeIconSmoke
{
    [STAThread]
    static void Main()
    {
        // 三个不同 exe 应给出三个不同图标（修复前会全部相同）
        var dir = @"C:\Windows\System32";
        var samples = new[]
        {
            Path.Combine(dir, "notepad.exe"),
            Path.Combine(dir, "cmd.exe"),
            Path.Combine(dir, "calc.exe"),
        };

        var hashes = new System.Collections.Generic.List<string>();
        foreach (var s in samples)
        {
            var icon = ShellIconCache.Get(s);
            if (icon is BitmapSource bs)
            {
                var pixels = new byte[bs.PixelWidth * bs.PixelHeight * 4];
                bs.CopyPixels(pixels, bs.PixelWidth * 4, 0);
                var hash = Convert.ToBase64String(System.Security.Cryptography.MD5.HashData(pixels));
                hashes.Add(hash);
                Console.WriteLine($"{Path.GetFileName(s)}  hash={hash[..12]}");
            }
            else
            {
                Console.WriteLine($"{Path.GetFileName(s)}  NULL");
            }
        }

        var distinct = System.Linq.Enumerable.Distinct(hashes).Count();
        Console.WriteLine(distinct == hashes.Count
            ? "[✓] 每个 exe 图标各不相同（修复生效）"
            : "[✗] 图标仍然重复（未修复）");
    }
}
