namespace QuickPalette.App;

using System.Windows;
using System.Windows.Controls.Primitives;

/// <summary>
/// 开关控件（2.7.0）：ToggleButton 子类，驱动模板 VSM 状态（On/Off）。
/// 为什么派生而不是纯样式：Trigger.Setter 的 TargetName 不支持 Freezable（TranslateTransform）
/// 会被 MC4111 拒绝；Trigger.EnterActions 又不保证初始化触发（默认已开的开关拇指会错位）。
/// 子类方案：模板首次套用即 GoToState(无动画) 定位正确；切换时 GoToState(带动画) 平滑过渡。
/// 独立类型也天然免疫"隐式 ToggleButton 样式改坏 ComboBox"的陷阱。
/// </summary>
public class Switch : ToggleButton
{
    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        GoState(animate: false); // 初始态：直接定位（含默认已开）
    }

    protected override void OnToggle()
    {
        base.OnToggle(); // 先翻转 IsChecked
        GoState(animate: true);
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        // 程序化改 IsChecked（回显设置/重置）也要走状态机
        if (e.Property == IsCheckedProperty && IsLoaded)
        {
            GoState(animate: true);
        }
    }

    private void GoState(bool animate)
    {
        try
        {
            var on = IsChecked == true;
            VisualStateManager.GoToState(this, on ? "On" : "Off", animate);
            VisualStateManager.GoToState(this, on ? "TrackOn" : "TrackOff", animate);
        }
        catch
        {
        }
    }
}
