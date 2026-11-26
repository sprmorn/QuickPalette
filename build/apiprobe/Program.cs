using System;
using QuickPalette.App.Services;

class PowerSmoke
{
    static void Main()
    {
        Check("十分钟后关机", PowerTimer.PowerAction.Shutdown, 600);
        Check("半小时后睡眠", PowerTimer.PowerAction.Sleep, 1800);
        Check("两小时后重启", PowerTimer.PowerAction.Restart, 7200);
        Check("三分钟后关机", PowerTimer.PowerAction.Shutdown, 180);
        Check("三十分钟后关机", PowerTimer.PowerAction.Shutdown, 1800);
        Check("五秒后关机", PowerTimer.PowerAction.Shutdown, 5);
        if (!PowerTimer.TryParse("十分钟后", out _, out _, out _))
        {
            Console.WriteLine("[✓] 无动作词不误触");
        }
        else
        {
            Console.WriteLine("[✗] 无动作词误触");
        }
    }

    static void Check(string text, PowerTimer.PowerAction expected, double seconds)
    {
        if (PowerTimer.TryParse(text, out var act, out var sec, out _))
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
