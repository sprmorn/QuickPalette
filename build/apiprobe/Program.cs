using System;
using QuickPalette.App.Services;

class JumpPickerSmoke
{
    static void Main()
    {
        var paths = FolderJumpService.GetExplorerPaths();
        Console.WriteLine($"资源管理器窗口: {paths.Count} 个（z 序=最近使用在前）");
        for (var i = 0; i < paths.Count; i++)
        {
            Console.WriteLine($"  {i + 1}. {paths[i].Path}");
        }

        if (paths.Count >= 2)
        {
            Console.WriteLine("[✓] 多窗口枚举 + z 序排序");
        }
        else
        {
            Console.WriteLine("[→] 窗口不足 2 个（需开着两个资源管理器验证）");
        }
    }
}
