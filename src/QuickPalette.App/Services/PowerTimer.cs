namespace QuickPalette.App.Services;

using System.Diagnostics;
using System.Text.RegularExpressions;

/// <summary>
/// 定时电源操作（工具箱 · 定时关机）：
/// 自然语言解析（"30分钟后关机"、"1小时后重启"、"23:30 睡眠"、"取消关机"）+
/// 系统 shutdown 命令执行（/s /r /h /a）；系统到点前自带提示。
/// </summary>
public static class PowerTimer
{
    public enum PowerAction
    {
        Shutdown,
        Restart,
        Sleep,
        Cancel,
    }

    private static readonly Regex Relative =
        new(@"^(?:(\d+(?:\.\d+)?)\s*(?:个)?\s*(秒|分钟|小时)|立即|马上)\s*(?:后)?\s*(关机|关机|重新启动|重启|睡眠|休眠)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex Absolute =
        new(@"^(\d{1,2})[:：](\d{2})\s*(?:后)?\s*(关机|重新启动|重启|睡眠|休眠)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex CancelPattern =
        new(@"^(取消|撤销|取消计划|取消关机|canceltimer)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>中文数字归一化："十分钟后"→"10分钟后"，"半小时"→"0.5小时"（≤99 足够日常）</summary>
    private static string NormalizeChinese(string text)
    {
        text = text.Replace("半小时", "0.5小时");
        var map = new (string Cn, int Val)[]
        {
            ("十九", 19), ("十八", 18), ("十七", 17), ("十六", 16), ("十五", 15),
            ("十四", 14), ("十三", 13), ("十二", 12), ("十一", 11),
            ("二十", 20), ("三十", 30), ("四十", 40), ("五十", 50),
            ("六十", 60), ("七十", 70), ("八十", 80), ("九十", 90),
            ("二十一", 21), ("三十一", 31), ("四十一", 41), ("五十一", 51),
            ("六十一", 61), ("七十一", 71), ("八十一", 81), ("九十一", 91),
            ("二十二", 22), ("二十三", 23), ("二十四", 24), ("二十五", 25),
            ("二十六", 26), ("二十七", 27), ("二十八", 28), ("二十九", 29),
            ("一", 1), ("二", 2), ("两", 2), ("三", 3), ("四", 4), ("五", 5),
            ("六", 6), ("七", 7), ("八", 8), ("九", 9), ("十", 10),
        };

        foreach (var (cn, val) in map)
        {
            // 仅替换量词前的中文数字（避免误伤普通文本）
            text = System.Text.RegularExpressions.Regex.Replace(text, cn + @"(?=\s*(?:个)?\s*(?:秒|分钟|小时))", val.ToString());
        }

        return text;
    }

    /// <summary>解析自然语言/命令参数；返回 false = 不认识</summary>
    public static bool TryParse(string? text, out PowerAction action, out double seconds, out string friendly)
    {
        action = PowerAction.Shutdown;
        seconds = 0;
        friendly = string.Empty;

        var t = (text ?? string.Empty).Trim().TrimEnd('。', '！');
        if (t.Length == 0)
        {
            return false;
        }

        t = NormalizeChinese(t);
        if (t.Length == 0)
        {
            return false;
        }

        if (CancelPattern.IsMatch(t))
        {
            action = PowerAction.Cancel;
            friendly = "取消定时";
            return true;
        }

        var m = Relative.Match(t);
        if (m.Success)
        {
            action = ActionOf(m.Groups[3].Value);
            var n = double.TryParse(m.Groups[1].Value, out var v) ? v : 0;
            if (m.Groups[1].Value.Length == 0)
            {
                n = 0; // 立即/马上
            }
            else
            {
                n = m.Groups[2].Value switch
                {
                    "秒" => v,
                    "小时" => v * 3600,
                    _ => v * 60,
                };
            }

            seconds = n;
            friendly = n <= 0 ? "立即" : Humanize(n);
            return true;
        }

        m = Absolute.Match(t);
        if (m.Success)
        {
            action = ActionOf(m.Groups[3].Value);
            var now = DateTime.Now;
            var at = new DateTime(now.Year, now.Month, now.Day, int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), 0);
            if (at <= now)
            {
                at = at.AddDays(1);
            }

            seconds = (at - now).TotalSeconds;
            friendly = $"今天 {m.Groups[1].Value}:{m.Groups[2].Value}";
            if (at.Day != now.Day)
            {
                friendly = $"明天 {m.Groups[1].Value}:{m.Groups[2].Value}";
            }

            return true;
        }

        return false;
    }

    private static PowerAction ActionOf(string word) => word switch
    {
        "重启" or "重新启动" => PowerAction.Restart,
        "睡眠" or "休眠" => PowerAction.Sleep,
        _ => PowerAction.Shutdown,
    };

    private static string Humanize(double seconds)
    {
        if (seconds < 60)
        {
            return $"{(int)seconds} 秒后";
        }

        if (seconds < 3600)
        {
            return $"{(int)(seconds / 60)} 分钟后";
        }

        return $"{seconds / 3600:0.#} 小时后";
    }

    public static string Describe(PowerAction action) => action switch
    {
        PowerAction.Restart => "重新启动",
        PowerAction.Sleep => "睡眠",
        PowerAction.Cancel => "取消定时",
        _ => "关机",
    };

    /// <summary>执行：shutdown /s|/r|/h|/a（/t 秒）；返回 null=成功，否则错误说明</summary>
    public static string? Execute(PowerAction action, double seconds)
    {
        try
        {
            var (file, args) = action switch
            {
                PowerAction.Cancel => ("shutdown.exe", "/a"),
                PowerAction.Restart => ("shutdown.exe", $"/r /t {(int)Math.Max(0, seconds)}"),
                PowerAction.Sleep => ("shutdown.exe", "/h"),
                _ => ("shutdown.exe", $"/s /t {(int)Math.Max(0, seconds)}"),
            };

            var psi = new ProcessStartInfo(file, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(3000);
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    /// <summary>命令参数用法提示</summary>
    public static string UsageHint => "例如：30分钟后关机 · 1小时后重启 · 23:30 睡眠 · 取消关机";
}
