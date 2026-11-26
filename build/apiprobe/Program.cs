using System;
using System.IO;
using System.Threading;
using QuickPalette.Infrastructure.Storage;

class HomeStoreSmoke
{
    static void Main()
    {
        var dir = Path.Combine(Path.GetTempPath(), "qp-home-smoke");
        Directory.CreateDirectory(dir);
        File.Delete(Path.Combine(dir, "pinned.json"));
        File.Delete(Path.Combine(dir, "usage.json"));

        // 最近使用：按时间倒序 + 上限
        var usage = new UsageStore(dir);
        usage.RecordLaunch("app-a");
        Thread.Sleep(120);
        usage.RecordLaunch("app-b");
        Thread.Sleep(120);
        usage.RecordLaunch("app-c");
        usage.RecordLaunch("app-b"); // b 最新
        var recent = usage.GetRecentIds(2);
        Console.WriteLine($"[最近] {string.Join(",", recent)}（期望 app-b,app-c）{(recent.Count == 2 && recent[0] == "app-b" && recent[1] == "app-c" ? " [✓]" : " [✗]")}");

        // 固定：切换/置顶/持久化
        var pinned = new PinnedStore(dir);
        var t1 = pinned.Toggle("app-x");
        Console.WriteLine($"[固定] Toggle(app-x)={t1}（期望 True）{(t1 && pinned.IsPinned("app-x") ? " [✓]" : " [✗]")}");
        pinned.Pin("app-y");
        pinned.Pin("app-x"); // 已存在 → 挪到最前
        var ids = pinned.GetIds();
        Console.WriteLine($"[顺序] {string.Join(",", ids)}（期望 app-x,app-y）{(ids.Count == 2 && ids[0] == "app-x" && ids[1] == "app-y" ? " [✓]" : " [✗]")}");
        pinned.Save();
        var reloaded = new PinnedStore(dir);
        Console.WriteLine($"[持久] 重载后 {string.Join(",", reloaded.GetIds())}（期望 app-x,app-y）{(reloaded.IsPinned("app-x") && reloaded.IsPinned("app-y") ? " [✓]" : " [✗]")}");
        Console.WriteLine(reloaded.Toggle("app-x") == false ? "[✓] 取消固定" : "[✗] Toggle 失败");
    }
}
