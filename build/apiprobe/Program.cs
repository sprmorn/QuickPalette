using System;
using QuickPalette.App.Services;

class PowerSmoke
{
    static void Main()
    {
        Check("30分钟后关机", PowerTimer.PowerAction.Shutdown, 30 * 60, "30 分钟后");
        Check("1小时后重启", PowerTimer.PowerAction.Restart, 3600, "1 小时后");
        Check("立即睡眠", PowerTimer.PowerAction.Sleep, 0, "立即");
        Check("取消关机", PowerTimer.PowerAction.Cancel, 0, "取消定时");
        Check("45秒后关机", PowerTimer.PowerAction.Shutdown, 45, "45 秒后");

        // 绝对时间：23:30（跨天判断只验解析成功+秒数为正）
        if (PowerTimer.TryParse("23:30 睡眠", out var act, out var sec, out var friendly))
        {
            Console.WriteLine($"[绝对] 23:30 睡眠 → {act} {sec:0}s {friendly}{(act == PowerTimer.PowerAction.Sleep && sec > 0 ? " [✓]" : " [✗]")}");
        }
        else
        {
            Console.WriteLine("[✗] 绝对时间解析失败");
        }

        if (!PowerTimer.TryParse("随便打字", out _, out _, out _))
        {
            Console.WriteLine("[✓] 非目标输入不误触");
        }
        else
        {
            Console.WriteLine("[✗] 非目标输入误触！");
        }
    }

    static void Check(string text, PowerTimer.PowerAction expected, double seconds, string friendly)
    {
        if (PowerTimer.TryParse(text, out var act, out var sec, out var fr))
        {
            var ok = act == expected && Math.Abs(sec - seconds) < 1;
            Console.WriteLine($"{(ok ? "[✓]" : "[✗]")} {text} → {act} {sec:0}s（期望 {expected} {seconds:0}s）");
        }
        else
        {
            Console.WriteLine($"[✗] {text} 解析失败");
        }
    }
}
