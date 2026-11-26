using System;
using System.IO;
using System.Runtime.InteropServices;
using QuickPalette.App.Services;

class IconDiag
{
    static void Main()
    {
        // 场景1：真实存在的文件（复制一个 docx）
        var realDoc = Path.Combine(Path.GetTempPath(), "诊断样本.docx");
        File.WriteAllText(realDoc, "x");
        Diag("真实文件 .docx", realDoc);

        // 场景2：真实文件夹
        var realDir = Path.Combine(Path.GetTempPath(), "诊断文件夹");
        Directory.CreateDirectory(realDir);
        Diag("真实文件夹", realDir);

        // 场景3：不存在（USEFILEATTRIBUTES 模式 = 冒烟已知可用）
        Diag("不存在 .pdf", Path.Combine(Path.GetTempPath(), "无此目录", "手册.pdf"));

        // 场景4：真实 exe
        var exe = typeof(IconDiag).Assembly.Location;
        Diag("真实 exe", exe);
    }

    static void Diag(string label, string path)
    {
        var icon = ShellIconCache.Get(path);
        Console.WriteLine($"{label,-14} → {(icon != null ? "图标✓" : "NULL 回退")}");
    }
}
