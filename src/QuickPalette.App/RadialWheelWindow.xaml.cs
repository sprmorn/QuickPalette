namespace QuickPalette.App;

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

/// <summary>轮盘扇区定义：标题 + 图标键（ToolbarIcons，可空）+ 动作 id + Shell 图标源（自定义槽用）</summary>
public sealed record WheelSlot(string Title, string? IconKey, string ActionId, System.Windows.Media.ImageSource? IconSource = null);

/// <summary>
/// 中键轮盘视觉窗（2.4.0）：8 扇区环形菜单，游戏"标点轮盘"交互——
/// 按住触发键甩方向、松开执行。纯视觉层：NoActivate + 不参与命中，
/// 输入全程由 RadialWheelService 轮询驱动（零钩子，游戏反作弊友好）。
/// 扇区=环形 Path（内圈死区 40px，选中阈值 42px），高亮随鼠标方向实时切换。
/// </summary>
public partial class RadialWheelWindow : Window
{
    private const double Size = 340;        // 窗口边长（DIP）
    private const double Center = Size / 2; // 圆心
    private const double InnerR = 40;       // 内圈死区半径（2.4.1：52→40，小幅度定位也生效）
    private const double OuterR = 160;      // 扇区外缘半径
    private const double SelectR = 42;      // 选中最小距离（2.4.1：58→42，与死区对齐）

    // 2.5.0：每个扇区的 Visual（图标面板或纯文字）入册跟踪——重建时一并移除。
    // 此前只删 shape/label 漏删图标面板，场景切换后新旧文案叠印（用户实拍"重叠"）。
    private readonly List<(WheelSlot Slot, Path Shape, FrameworkElement Visual)> _sectors = new();
    private int _selected = -1;
    private int _pending = -1;   // 边界滞回：候选扇区需稳定 2 帧才切换（2.4.1）
    private int _pendingFrames;

    public RadialWheelWindow()
    {
        InitializeComponent();
    }

    /// <summary>对截屏/录屏隐形（WDA），演示模式放开（2.6.1）——
    /// 轮盘调出的截图/录屏不应拍到轮盘本身；提示卡同款保护，DemoMode 热切换。</summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Services.DemoMode.Apply(new System.Windows.Interop.WindowInteropHelper(this).Handle);
    }

    /// <summary>当前选中的扇区动作 id（未选中为 null）</summary>
    public string? SelectedAction => _selected >= 0 ? _sectors[_selected].Slot.ActionId : null;

    /// <summary>中心显示的场景名（如"通用"/"窗口"/"文件 3 个"）</summary>
    public string HubText
    {
        get => HubLabel.Text;
        set => HubLabel.Text = value;
    }

    /// <summary>构建扇区（每次打开按场景重建，旧元素全量清理）</summary>
    public void BuildSectors(IReadOnlyList<WheelSlot> slots)
    {
        foreach (var (_, shape, visual) in _sectors)
        {
            Root.Children.Remove(shape);
            Root.Children.Remove(visual);
        }

        _sectors.Clear();
        _selected = -1;
        _pending = -1;
        _pendingFrames = 0;

        for (var i = 0; i < slots.Count && i < 8; i++)
        {
            // 0°=正上，顺时针；扇区 45°，留 3° 缝隙
            var mid = (i * 45.0) - 90.0; // WPF 角度：0°=右，-90°=上
            var a0 = (mid - 21.0) * Math.PI / 180.0;
            var a1 = (mid + 21.0) * Math.PI / 180.0;

            var p0 = new Point(Center + InnerR * Math.Cos(a0), Center + InnerR * Math.Sin(a0));
            var p1 = new Point(Center + OuterR * Math.Cos(a0), Center + OuterR * Math.Sin(a0));
            var p2 = new Point(Center + OuterR * Math.Cos(a1), Center + OuterR * Math.Sin(a1));
            var p3 = new Point(Center + InnerR * Math.Cos(a1), Center + InnerR * Math.Sin(a1));

            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(p0, true, true);
                ctx.LineTo(p1, false, false);
                ctx.ArcTo(p2, new Size(OuterR, OuterR), 0, false, SweepDirection.Clockwise, false, false);
                ctx.LineTo(p3, false, false);
                ctx.ArcTo(p0, new Size(InnerR, InnerR), 0, false, SweepDirection.Counterclockwise, false, false);
            }

            geo.Freeze();

            var shape = new Path
            {
                Data = geo,
                Fill = new SolidColorBrush(Color.FromArgb(0x33, 0x20, 0x22, 0x26)),
                Stroke = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)),
                StrokeThickness = 1,
            };
            Root.Children.Insert(0, shape); // 扇区在中心圆之下

            // 视觉体：优先"图标+文字"面板，无图标则纯文字——每扇区只建一个 Visual
            var lx = Center + ((InnerR + OuterR) / 2) * Math.Cos(mid * Math.PI / 180.0);
            var ly = Center + ((InnerR + OuterR) / 2) * Math.Sin(mid * Math.PI / 180.0);
            FrameworkElement? icon = null;
            if (slots[i].IconSource != null)
            {
                // 自定义槽：Shell 真实图标（文件夹/文件/软件本尊图标）
                icon = new Image
                {
                    Source = slots[i].IconSource,
                    Width = 18,
                    Height = 18,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                };
            }
            else if (!string.IsNullOrEmpty(slots[i].IconKey))
            {
                try
                {
                    icon = Screenshot.ToolbarIcons.Create(slots[i].IconKey!, 18, new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)));
                }
                catch
                {
                }
            }

            FrameworkElement visual;
            if (icon != null)
            {
                var panel = new StackPanel { Orientation = Orientation.Vertical, IsHitTestVisible = false };
                icon.HorizontalAlignment = HorizontalAlignment.Center;
                panel.Children.Add(icon);
                panel.Children.Add(new TextBlock
                {
                    Text = slots[i].Title,
                    Foreground = new SolidColorBrush(Color.FromArgb(0xDD, 0xFF, 0xFF, 0xFF)),
                    FontSize = 11.5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextAlignment = TextAlignment.Center,
                    MaxWidth = 58,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
                Canvas.SetLeft(panel, lx - 32);
                Canvas.SetTop(panel, ly - 26);
                Root.Children.Add(panel);
                visual = panel;
            }
            else
            {
                var label = new TextBlock
                {
                    Text = slots[i].Title,
                    Foreground = new SolidColorBrush(Color.FromArgb(0xDD, 0xFF, 0xFF, 0xFF)),
                    FontSize = 12,
                    TextAlignment = TextAlignment.Center,
                    Width = 64,
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(label, lx - 32);
                Canvas.SetTop(label, ly - 10);
                Root.Children.Add(label);
                visual = label;
            }

            _sectors.Add((slots[i], shape, visual));
        }
    }

    /// <summary>按鼠标方向更新高亮（dx/dy 为相对圆心的 DIP 向量，dist 为 DIP 距离）</summary>
    public void UpdateSelection(double dx, double dy, double dist)
    {
        var next = -1;
        if (dist >= SelectR)
        {
            var deg = Math.Atan2(dy, dx) * 180.0 / Math.PI + 90.0; // 0=正上，顺时针
            if (deg < 0)
            {
                deg += 360.0;
            }

            // 2.4.1 精准化：均匀边界（floor）替代 Math.Round——
            // .NET 的 Round 是银行家舍入（0.5→0、1.5→2），会让扇区边界不对称=某些方向天生偏一边
            next = (int)(Math.Floor((deg + 22.5) / 45.0) % 8);
            if (next >= _sectors.Count)
            {
                next = -1;
            }
        }

        // 边界滞回：候选扇区需连续 2 帧（~60ms）保持才切换，消除边界抖动/手抖跳格
        if (next != _selected)
        {
            if (next == _pending)
            {
                _pendingFrames++;
            }
            else
            {
                _pending = next;
                _pendingFrames = 1;
            }

            if (_pendingFrames < 2)
            {
                return;
            }
        }
        else
        {
            _pending = next;
            _pendingFrames = 1;
        }

        if (next == _selected)
        {
            return;
        }

        for (var i = 0; i < _sectors.Count; i++)
        {
            var on = i == next;
            _sectors[i].Shape.Fill = new SolidColorBrush(on
                ? Color.FromArgb(0x66, 0x4C, 0x8D, 0xFF)
                : Color.FromArgb(0x33, 0x20, 0x22, 0x26));
            _sectors[i].Shape.StrokeThickness = on ? 1.6 : 1;
            _sectors[i].Shape.Stroke = new SolidColorBrush(on
                ? Color.FromArgb(0xAA, 0x4C, 0x8D, 0xFF)
                : Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
        }

        _selected = next;
    }

    /// <summary>显示在屏幕指定圆心处（淡入 120ms）</summary>
    public void ShowAt(double screenCenterX, double screenCenterY)
    {
        Left = screenCenterX - (Size / 2);
        Top = screenCenterY - (Size / 2);
        Opacity = 0;
        Show();
        var anim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        };
        BeginAnimation(OpacityProperty, anim);
    }

    /// <summary>收起（淡出 80ms 后隐藏）</summary>
    public void HideWheel()
    {
        var anim = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(80));
        anim.Completed += (_, _) =>
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
            Hide();
        };
        BeginAnimation(OpacityProperty, anim);
    }
}
