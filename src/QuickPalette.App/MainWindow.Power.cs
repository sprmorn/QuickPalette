namespace QuickPalette.App;

using System.Collections.ObjectModel;
using System.Windows;
using QuickPalette.App.Services;

/// <summary>
/// 定时关机（工具箱 · 定时电源）：自然语言直通（"30分钟后关机"/"23:30 睡眠"/"取消关机"）
/// 与命令模式（&gt;关机 30分钟后）双入口；执行前二次确认。
/// </summary>
public partial class MainWindow
{
    /// <summary>自然语言命中 → 渲染一条"可执行"结果项</summary>
    private void ApplyPowerTimerResult(string query, int version, PowerTimer.PowerAction action, double seconds, string friendly)
    {
        var cmd = new CommandItem
        {
            Name = query,
            Usage = query,
            Description = action == PowerTimer.PowerAction.Cancel
                ? "取消已安排的定时关机/重启 · 回车执行"
                : $"定时{PowerTimer.Describe(action)}（{friendly}）· 回车执行",
            Execute = _ => ConfirmAndRunPower(action, seconds, friendly),
        };

        var items = new ObservableCollection<ResultDisplayItem> { CreateCommandDisplayItem(cmd, query, 0) };
        ApplyDisplay(items, null, version);
    }

    /// <summary>命令执行：把命令参数按自然语言解析（空参数=立即）</summary>
    private void RunPowerCommand(string args, PowerTimer.PowerAction fallback)
    {
        var text = (args ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            ConfirmAndRunPower(fallback, 0, "立即");
            return;
        }

        // 参数可能是"30分钟后"这类时间词 → 补动作词再解析
        if (PowerTimer.TryParse(text, out var action, out var seconds, out var friendly))
        {
            // 解析出的动作优先（"30分钟后重启"里带了动作）
            ConfirmAndRunPower(action, seconds, friendly);
            return;
        }

        if (PowerTimer.TryParse(text + PowerTimer.Describe(fallback), out action, out seconds, out friendly))
        {
            ConfirmAndRunPower(action, seconds, friendly);
            return;
        }

        ShowMessage("时间格式不认识。" + Environment.NewLine + PowerTimer.UsageHint,
            "定时电源", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>二次确认后执行；结果即时反馈</summary>
    private void ConfirmAndRunPower(PowerTimer.PowerAction action, double seconds, string friendly)
    {
        try
        {
            if (action != PowerTimer.PowerAction.Cancel)
            {
                var ok = ShowMessage(
                    $"将在{friendly}{PowerTimer.Describe(action)}。" + Environment.NewLine + Environment.NewLine +
                    "系统到点前会再提示；期间可输入「取消关机」撤销。" + Environment.NewLine + "确定安排吗？",
                    "定时电源", MessageBoxButton.OKCancel, MessageBoxImage.Question);
                if (ok != MessageBoxResult.OK)
                {
                    return;
                }
            }

            var error = PowerTimer.Execute(action, seconds);
            if (error == null)
            {
                var text = action == PowerTimer.PowerAction.Cancel
                    ? "已取消定时计划"
                    : $"已安排：{friendly}{PowerTimer.Describe(action)}";
                ShowMessage(text, "定时电源", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                ShowMessage("执行失败：" + error, "定时电源", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Power timer failed");
            ShowMessage("执行失败：" + ex.Message, "定时电源", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
