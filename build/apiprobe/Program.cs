using System;
using QuickPalette.App.Services;

class RecentFilesSmoke
{
    static void Main()
    {
        var files = RecentFiles.Get(6);
        Console.WriteLine($"最近文件: {files.Count} 条");
        foreach (var f in files)
        {
            Console.WriteLine($"  {f.Name}  ({f.Path})");
        }

        Console.WriteLine(files.Count > 0 ? "[✓]" : "[✗] 空（COM 解析失败？）");
    }
}
