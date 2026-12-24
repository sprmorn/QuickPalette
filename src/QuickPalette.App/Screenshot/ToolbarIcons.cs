// 图标数据取自 svg/ 目录（iconfont 风格 48×48 viewBox、描边宽 4）；
// 如需重新生成请更新 svg/ 后同步本文件。
namespace QuickPalette.App.Screenshot;

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;

/// <summary>
/// 工具栏矢量图标：48×48 画布放进 Viewbox，描边随缩放保持比例；
/// 着色跟随按钮前景色（描边/填充自动区分）。
/// </summary>
internal static class ToolbarIcons
{
    private sealed record IconPath(string D, bool Filled);

    private static readonly Dictionary<string, IconPath[]> Data = new()
    {
        // 选择（SmartSelect 十字 + 光标）
        ["select"] = new IconPath[]
        {
            new("M24 4V12", false),
            new("M22 22L42 26L36 30L42 36L36 42L30 36L26 42L22 22Z", false),
            new("M38.1421 9.85789L32.4853 15.5147", false),
            new("M9.85787 38.1421L15.5147 32.4853", false),
            new("M4 24H12", false),
            new("M9.85795 9.85787L15.5148 15.5147", false),
        },

        // 矩形
        ["rect"] = new IconPath[]
        {
            new("M42 8H6C4.89543 8 4 8.89543 4 10V38C4 39.1046 4.89543 40 6 40H42C43.1046 40 44 39.1046 44 38V10C44 8.89543 43.1046 8 42 8Z", false),
        },

        // 圆形
        ["ellipse"] = new IconPath[]
        {
            new("M4 24A20 20 0 1 0 44 24A20 20 0 1 0 4 24Z", false),
        },

        // 箭头
        ["arrow"] = new IconPath[]
        {
            new("M29 37H11V19", false),
            new("M11 36.9998L36.4559 11.5439", false),
        },

        // 画笔（铅笔）
        ["brush"] = new IconPath[]
        {
            new("M30.9995 8.99902L38.9995 16.999", false),
            new("M7.99953 31.999L35.9994 4L43.9995 11.999L15.9995 39.999L5.99951 41.999L7.99953 31.999Z", false),
            new("M8.99951 31.999L15.9995 38.999", false),
            new("M12.9995 34.999L34.9995 12.999", false),
        },

        // 荧光笔
        ["highlight"] = new IconPath[]
        {
            new("M6 44L6 25H12V17H36V25H42V44H6Z", false),
            new("M17 17V8L31 4V17", false),
        },

        // 文字
        ["text"] = new IconPath[]
        {
            new("M9 6H39A3 3 0 0 1 42 9V39A3 3 0 0 1 39 42H9A3 3 0 0 1 6 39V9A3 3 0 0 1 9 6Z", false),
            new("M16 19V16H32V19", false),
            new("M22 34H26", false),
            new("M24 18L24 34", false),
        },

        // 马赛克（实心方块）
        ["mosaic"] = new IconPath[]
        {
            new("M44 36H36V44H44V36Z", true),
            new("M28 36H20V44H28V36Z", true),
            new("M12 36H4V44H12V36Z", true),
            new("M44 20H36V28H44V20Z", true),
            new("M28 20H20V28H28V20Z", true),
            new("M12 20H4V28H12V20Z", true),
            new("M44 4H36V12H44V4Z", true),
            new("M28 4H20V12H28V4Z", true),
            new("M12 4H4V12H12V4Z", true),
            new("M20 12H12V20H20V12Z", true),
            new("M20 28H12V36H20V28Z", true),
            new("M36 12H28V20H36V12Z", true),
            new("M36 28H28V36H36V28Z", true),
        },

        // 橡皮擦
        ["eraser"] = new IconPath[]
        {
            new("M4 42H44", false),
            new("M31 4L7 28L13 34H21L41 14L31 4Z", false),
        },

        // 撤销
        ["undo"] = new IconPath[]
        {
            new("M11.2721 36.7279C14.5294 39.9853 19.0294 42 24 42C33.9411 42 42 33.9411 42 24C42 14.0589 33.9411 6 24 6C19.0294 6 14.5294 8.01472 11.2721 11.2721C9.61407 12.9301 6 17 6 17", false),
            new("M6 9V17H14", false),
        },

        // 重做（前进）
        ["redo"] = new IconPath[]
        {
            new("M38 33C38 25.7011 33.897 19.4168 28 16.5919C25.8653 15.5693 23.4954 15 21 15C11.6112 15 4 23.0589 4 33", false),
            new("M30 28L38 33L44 25", false),
        },

        // 复制
        ["copy"] = new IconPath[]
        {
            new("M13 12.4316V7.8125C13 6.2592 14.2592 5 15.8125 5H40.1875C41.7408 5 43 6.2592 43 7.8125V32.1875C43 33.7408 41.7408 35 40.1875 35H35.5163", false),
            new("M32.1875 13H7.8125C6.2592 13 5 14.2592 5 15.8125V40.1875C5 41.7408 6.2592 43 7.8125 43H32.1875C33.7408 43 35 41.7408 35 40.1875V15.8125C35 14.2592 33.7408 13 32.1875 13Z", false),
        },

        // 保存
        ["save"] = new IconPath[]
        {
            new("M39.3 6H8.7C7.20883 6 6 7.20883 6 8.7V39.3C6 40.7912 7.20883 42 8.7 42H39.3C40.7912 42 42 40.7912 42 39.3V8.7C42 7.20883 40.7912 6 39.3 6Z", false),
            new("M32 6V24H15V6H32Z", false),
            new("M26 13V17", false),
            new("M10.9971 6H35.9986", false),
        },

        // 钉图（大头钉）
        ["pin"] = new IconPath[]
        {
            new("M10.6963 17.5042C13.3347 14.8657 16.4701 14.9387 19.8781 16.8076L32.62 9.74509L31.8989 4.78683L43.2126 16.1005L38.2656 15.3907L31.1918 28.1214C32.9752 31.7589 33.1337 34.6647 30.4953 37.3032C30.4953 37.3032 26.235 33.0429 22.7171 29.525L6.44305 41.5564L18.4382 25.2461C14.9202 21.7281 10.6963 17.5042 10.6963 17.5042Z", false),
        },

        // 长截图
        ["long"] = new IconPath[]
        {
            new("M16 6H8C6.89543 6 6 6.89543 6 8V16", false),
            new("M16 42H8C6.89543 42 6 41.1046 6 40V32", false),
            new("M32 42H40C41.1046 42 42 41.1046 42 40V32", false),
            new("M32 6H40C41.1046 6 42 6.89543 42 8V16", false),
            new("M16 14H32A2 2 0 0 1 34 16V32A2 2 0 0 1 32 34H16A2 2 0 0 1 14 32V16A2 2 0 0 1 16 14Z", false),
        },

        // 关闭
        ["exit"] = new IconPath[]
        {
            new("M8 8L40 40", false),
            new("M8 40L40 8", false),
        },

        // U盘（svg/new）
        ["usb"] = new IconPath[]
        {
            new("M8 22C8 20.8954 8.89543 20 10 20H38C39.1046 20 40 20.8954 40 22V42C40 43.1046 39.1046 44 38 44H10C8.89543 44 8 43.1046 8 42V22Z", false),
            new("M15 4H33V20H15V4Z", false),
            new("M21 10V12", false),
            new("M27 10V12", false),
        },

        // 弹出（svg/new）
        ["usb-eject"] = new IconPath[]
        {
            new("M9 6H39A3 3 0 0 1 42 9V39A3 3 0 0 1 39 42H9A3 3 0 0 1 6 39V9A3 3 0 0 1 9 6Z", false),
            new("M19 14L29 24L19 34", false),
        },

        // 文件夹（svg/new）
        ["usb-folder"] = new IconPath[]
        {
            new("M4 9V41L9 21H39.5V15C39.5 13.8954 38.6046 13 37.5 13H24L19 7H6C4.89543 7 4 7.89543 4 9Z", false),
            new("M40 41L44 21H8.8125L4 41H40Z", false),
        },

        // 移动硬盘（svg/new）
        ["usb-disk"] = new IconPath[]
        {
            new("M39 6H9C7.34315 6 6 7.34315 6 9V39C6 40.6569 7.34315 42 9 42H39C40.6569 42 42 40.6569 42 39V9C42 7.34315 40.6569 6 39 6Z", false),
            new("M32 6H16V16H32V6Z", false),
            new("M17 36H31", false),
        },

        // ---- 设置页导航（svg/set）----

        // 应用管理
        ["nav-apps"] = new IconPath[]
        {
            new("M41 13.9997L24 4L7 13.9997V33.9998L24 44L41 33.9998V13.9997Z", false),
            new("M16 18.9976L23.9932 24.0002L31.9951 18.9976", false),
            new("M24 24V33", false),
        },

        // 快捷键
        ["nav-hotkey"] = new IconPath[]
        {
            new("M42 7H6C4.89543 7 4 7.89543 4 9V37C4 38.1046 4.89543 39 6 39H42C43.1046 39 44 38.1046 44 37V9C44 7.89543 43.1046 7 42 7Z", false),
            new("M12 19H14", false),
            new("M21 19H23", false),
            new("M29 19H36", false),
            new("M12 28H36", false),
        },

        // 截图
        ["nav-screenshot"] = new IconPath[]
        {
            new("M10 42C13.3137 42 16 39.3137 16 36C16 32.6863 13.3137 30 10 30C6.68629 30 4 32.6863 4 36C4 39.3137 6.68629 42 10 42Z", false),
            new("M40.0615 8C24 28.4331 15.8047 38.6805 14.2426 40.2426C11.8995 42.5858 8.10047 42.5858 5.75732 40.2426", false),
            new("M38 42C41.3137 42 44 39.3137 44 36C44 32.6863 41.3137 30 38 30C34.6863 30 32 32.6863 32 36C32 39.3137 34.6863 42 38 42Z", false),
            new("M42.2424 40.2426C39.8993 42.5858 36.1003 42.5858 33.7571 40.2426C32.195 38.6805 23.9998 28.446 8.00049 8", false),
        },

        // 工具箱
        ["nav-toolbox"] = new IconPath[]
        {
            new("M8 25V38C8 39.6569 9.34315 41 11 41H37C38.6569 41 40 39.6569 40 38V25", false),
            new("M5 15C5 13.8954 5.89543 13 7 13H41C42.1046 13 43 13.8954 43 15V23C43 24.1046 42.1046 25 41 25H7C5.89543 25 5 24.1046 5 23V15Z", false),
            new("M31 13V9C31 7.89543 30.1046 7 29 7H19C17.8954 7 17 7.89543 17 9V13", false),
            new("M15 23V29", false),
            new("M33 23V29", false),
        },

        // AI 助手（来源：svg/toolbox/机器人1_robot-one.svg，用户提供的机器人 SVG）
        ["nav-ai"] = new IconPath[]
        {
            new("M11 18H37C38.1046 18 39 18.8954 39 20V40C39 41.1046 38.1046 42 37 42H11C9.89543 42 9 41.1046 9 40V20C9 18.8954 9.89543 18 11 18Z", false),
            new("M19 26C19 27.1046 18.1046 28 17 28C15.8954 28 15 27.1046 15 26C15 24.8954 15.8954 24 17 24C18.1046 24 19 24.8954 19 26Z", true),
            new("M33 26C33 27.1046 32.1046 28 31 28C29.8954 28 29 27.1046 29 26C29 24.8954 29.8954 24 31 24C32.1046 24 33 24.8954 33 26Z", true),
            new("M20 32C18.8954 32 18 32.8954 18 34C18 35.1046 18.8954 36 20 36V32ZM28 36C29.1046 36 30 35.1046 30 34C30 32.8954 29.1046 32 28 32V36ZM20 36H28V32H20V36Z", true),
            new("M24 10V18", false),
            new("M4 26V34", false),
            new("M44 26V34", false),
            new("M24 6C25.1046 6 26 6.89543 26 8C26 9.10457 25.1046 10 24 10C22.8954 10 22 9.10457 22 8C22 6.89543 22.8954 6 24 6Z", true),
        },

        // 通用
        ["nav-general"] = new IconPath[]
        {
            new("M11 16V42", false),
            new("M24 29V42", false),
            new("M24 19V6", false),
            new("M37 6V32", false),
            new("M11 16C13.7614 16 16 13.7614 16 11C16 8.23858 13.7614 6 11 6C8.23858 6 6 8.23858 6 11C6 13.7614 8.23858 16 11 16Z", false),
            new("M24 29C26.7614 29 29 26.7614 29 24C29 21.2386 26.7614 19 24 19C21.2386 19 19 21.2386 19 24C19 26.7614 21.2386 29 24 29Z", false),
            new("M37 42C39.7614 42 42 39.7614 42 37C42 34.2386 39.7614 32 37 32C34.2386 32 32 34.2386 32 37C32 39.7614 34.2386 42 37 42Z", false),
        },

        // 过滤规则
        ["nav-filters"] = new IconPath[]
        {
            new("M8 44L8 6C8 4.89543 8.89543 4 10 4H38C39.1046 4 40 4.89543 40 6V44L24 35.7273L8 44Z", false),
            new("M23.9497 13.9497L23.9497 25.9497", false),
            new("M17.9497 19.9497L29.9497 19.9497", false),
        },

        // 备份
        ["nav-backup"] = new IconPath[]
        {
            new("M39.3 6H8.7C7.20883 6 6 7.20883 6 8.7V39.3C6 40.7912 7.20883 42 8.7 42H39.3C40.7912 42 42 40.7912 42 39.3V8.7C42 7.20883 40.7912 6 39.3 6Z", false),
            new("M32 6V24H15V6H32Z", false),
            new("M26 13V17", false),
            new("M10.9971 6H35.9986", false),
        },

        // 关于
        ["nav-about"] = new IconPath[]
        {
            new("M24 44C29.5228 44 34.5228 41.7614 38.1421 38.1421C41.7614 34.5228 44 29.5228 44 24C44 18.4772 41.7614 13.4772 38.1421 9.85786C34.5228 6.23858 29.5228 4 24 4C18.4772 4 13.4772 6.23858 9.85786 9.85786C6.23858 13.4772 4 18.4772 4 24C4 29.5228 6.23858 34.5228 9.85786 38.1421C13.4772 41.7614 18.4772 44 24 44Z", false),
            new("M24 11C25.3807 11 26.5 12.1193 26.5 13.5C26.5 14.8807 25.3807 16 24 16C22.6193 16 21.5 14.8807 21.5 13.5C21.5 12.1193 22.6193 11 24 11Z", true),
            new("M24.5 34V20H23.5H22.5", false),
            new("M21 34H28", false),
        },

        // 设置（齿轮）
        ["nav-setting"] = new IconPath[]
        {
            new("M18.2838 43.1713C14.9327 42.1736 11.9498 40.3213 9.58787 37.867C10.469 36.8227 11 35.4734 11 34.0001C11 30.6864 8.31371 28.0001 5 28.0001C4.79955 28.0001 4.60139 28.01 4.40599 28.0292C4.13979 26.7277 4 25.3803 4 24.0001C4 21.9095 4.32077 19.8938 4.91579 17.9995C4.94381 17.9999 4.97188 18.0001 5 18.0001C8.31371 18.0001 11 15.3138 11 12.0001C11 11.0488 10.7786 10.1493 10.3846 9.35011C12.6975 7.1995 15.5205 5.59002 18.6521 4.72314C19.6444 6.66819 21.6667 8.00013 24 8.00013C26.3333 8.00013 28.3556 6.66819 29.3479 4.72314C32.4795 5.59002 35.3025 7.1995 37.6154 9.35011C37.2214 10.1493 37 11.0488 37 12.0001C37 15.3138 39.6863 18.0001 43 18.0001C43.0281 18.0001 43.0562 17.9999 43.0842 17.9995C43.6792 19.8938 44 21.9095 44 24.0001C44 25.3803 43.8602 26.7277 43.594 28.0292C43.3986 28.01 43.2005 28.0001 43 28.0001C39.6863 28.0001 37 30.6864 37 34.0001C37 35.4734 37.531 36.8227 38.4121 37.867C36.0502 40.3213 33.0673 42.1736 29.7162 43.1713C28.9428 40.752 26.676 39.0001 24 39.0001C21.324 39.0001 19.0572 40.752 18.2838 43.1713Z", false),
            new("M24 31C27.866 31 31 27.866 31 24C31 20.134 27.866 17 24 17C20.134 17 17 20.134 17 24C17 27.866 20.134 31 24 31Z", false),
        },

        // ---- 链接助手（svg/link）----

        // 网盘
        ["link-cloud"] = new IconPath[]
        {
            new("M12 33C8.66666 33 4 31.5 4 25.5C4 18.5 11 17 13 17C14 13.5 16 8 24 8C31 8 34 12 35 15.5C35 15.5 44 16.5 44 25C44 31 40 33 36 33", false),
            new("M18 33L24 38L32 28", false),
        },

        // 下载
        ["link-download"] = new IconPath[]
        {
            new("M6 24.0083V42H42V24", false),
            new("M33 23L24 32L15 23", false),
            new("M23.9917 6V32", false),
        },

        // 远程（显示器）
        ["link-remote"] = new IconPath[]
        {
            new("M5 8C5 6.89543 5.89543 6 7 6H41C42.1046 6 43 6.89543 43 8V32C43 33.1046 42.1046 34 41 34H7C5.89543 34 5 33.1046 5 32V8Z", false),
            new("M5 26C5 24.8954 5.89543 24 7 24H41C42.1046 24 43 24.8954 43 26V32C43 33.1046 42.1046 34 41 34H7C5.89543 34 5 33.1046 5 32V26Z", false),
            new("M22 12L18 17", false),
            new("M28 14L25 18", false),
            new("M22 29A2 2 0 1 0 26 29A2 2 0 1 0 22 29Z", true),
            new("M17 34L14 42H34L31 34", false),
        },

        // 会议（视频会议）
        ["link-meeting"] = new IconPath[]
        {
            new("M4 10C4 8.89543 4.89543 8 6 8H34C35.1046 8 36 8.89543 36 10V19L44 13V36L36 30V38C36 39.1046 35.1046 40 34 40H6C4.89543 40 4 39.1046 4 38V10Z", false),
            new("M10 16V20", false),
            new("M15 14V22", false),
            new("M20 16V20", false),
        },

        // 影音（播放）
        ["link-media"] = new IconPath[]
        {
            new("M24 44C35.0457 44 44 35.0457 44 24C44 12.9543 35.0457 4 24 4C12.9543 4 4 12.9543 4 24C4 35.0457 12.9543 44 24 44Z", false),
            new("M20 24V17.0718L26 20.5359L32 24L26 27.4641L20 30.9282V24Z", false),
        },

        // 网页（地球）
        ["link-web"] = new IconPath[]
        {
            new("M24 15C28.9706 15 33 19.0294 33 24C33 28.9706 28.9706 33 24 33C19.0294 33 15 28.9706 15 24C15 19.0294 19.0294 15 24 15ZM24 15H41.8654M17 42.7408L29.6439 31M6 15.2717L16.8751 29.552M24 44C35.0457 44 44 35.0457 44 24C44 12.9543 35.0457 4 24 4C12.9543 4 4 12.9543 4 24C4 35.0457 12.9543 44 24 44Z", false),
        },

        // 浏览器窗口（降级提示）
        ["link-browser"] = new IconPath[]
        {
            new("M42 18V40C42 41.1046 41.1046 42 40 42H8C6.89543 42 6 41.1046 6 40V18", false),
            new("M6 8C6 6.89543 6.89543 6 8 6H40C41.1046 6 42 6.89543 42 8V18H6V8Z", false),
            new("M12 14C13.1046 14 14 13.1046 14 12C14 10.8954 13.1046 10 12 10C10.8954 10 10 10.8954 10 12C10 13.1046 10.8954 14 12 14Z", true),
            new("M18 14C19.1046 14 20 13.1046 20 12C20 10.8954 19.1046 10 18 10C16.8954 10 16 10.8954 16 12C16 13.1046 16.8954 14 18 14Z", true),
            new("M24 14C25.1046 14 26 13.1046 26 12C26 10.8954 25.1046 10 24 10C22.8954 10 22 10.8954 22 12C22 13.1046 22.8954 14 24 14Z", true),
        },

        // 打开（跳转）
        ["link-open"] = new IconPath[]
        {
            new("M28 6H42V20", false),
            new("M42 29.4737V39C42 40.6569 40.6569 42 39 42H9C7.34315 42 6 40.6569 6 39V9C6 7.34315 7.34315 6 9 6L18 6", false),
            new("M25.7998 22.1999L41.0998 6.8999", false),
        },

        // 其他（信封）
        ["link-mail"] = new IconPath[]
        {
            new("M4 39H44V24V9H24H4V24V39Z", false),
            new("M4 9L24 24L44 9", false),
            new("M24 9H4V24", false),
            new("M44 24V9H24", false),
        },

        // 链接（设置入口）
        ["link-main"] = new IconPath[]
        {
            new("M24.7073 9.56521L9.85801 24.4145C6.34329 27.9292 6.34329 33.6277 9.85801 37.1424V37.1424C13.3727 40.6571 19.0712 40.6571 22.5859 37.1424L40.2636 19.4647C42.6067 17.1216 42.6067 13.3226 40.2636 10.9794V10.9794C37.9205 8.63628 34.1215 8.63628 31.7783 10.9794L14.1007 28.6571C12.9291 29.8287 12.9291 31.7282 14.1007 32.8997V32.8997C15.2722 34.0713 17.1717 34.0713 18.3433 32.8997L33.1925 18.0505", false),
        },

        // ---- OCR 与扫码（svg/ocr）----

        // UI 通用：上传（svg/上传_upload）
        ["ui-upload"] = new IconPath[]
        {
            new("M6 24.0083V42H42V24", false),
            new("M33 15L24 6L15 15", false),
            new("M23.9917 32V6", false),
        },

        // UI 通用：大头钉（svg/大头钉_pin）
        ["ui-pin"] = new IconPath[]
        {
            new("M10.6963 17.5042C13.3347 14.8657 16.4701 14.9387 19.8781 16.8076L32.62 9.74509L31.8989 4.78683L43.2126 16.1005L38.2656 15.3907L31.1918 28.1214C32.9752 31.7589 33.1337 34.6647 30.4953 37.3032C30.4953 37.3032 26.235 33.0429 22.7171 29.525L6.44305 41.5564L18.4382 25.2461C14.9202 21.7281 10.6963 17.5042 10.6963 17.5042Z", false),
        },

        // UI 通用：关闭（svg/关闭_close）
        ["ui-close"] = new IconPath[]
        {
            new("M8 8L40 40", false),
            new("M8 40L40 8", false),
        },

        // UI 通用：复制（svg/复制_copy）——超级中转窗条目右侧一键复制
        ["ui-copy"] = new IconPath[]
        {
            new("M13 12.4316V7.8125C13 6.2592 14.2592 5 15.8125 5H40.1875C41.7408 5 43 6.2592 43 7.8125V32.1875C43 33.7408 41.7408 35 40.1875 35H35.5163", false),
            new("M32.1875 13H7.8125C6.2592 13 5 14.2592 5 15.8125V40.1875C5 41.7408 6.2592 43 7.8125 43H32.1875C33.7408 43 35 41.7408 35 40.1875V15.8125C35 14.2592 33.7408 13 32.1875 13Z", false),
        },

        // 文字识别（扫描框+文字行）
        ["ocr"] = new IconPath[]
        {
            new("M16 6H8C6.89543 6 6 6.89543 6 8V16", false),
            new("M16 42H8C6.89543 42 6 41.1046 6 40V32", false),
            new("M32 42H40C41.1046 42 42 41.1046 42 40V32", false),
            new("M32 6H40C41.1046 6 42 6.89543 42 8V16", false),
            new("M34 24L14 24", false),
            new("M34 16L14 16", false),
            new("M34 32L14 32", false),
        },

        // 翻译（来自 svg/翻译_translate.svg：A + 文字，48 网格描边）
        ["translate"] = new IconPath[]
        {
            new("M28.2857 37H39.7143M42 42L39.7143 37L42 42ZM26 42L28.2857 37L26 42ZM28.2857 37L34 24L39.7143 37H28.2857Z", false),
            new("M16 6L17 9", false),
            new("M6 11H28", false),
            new("M10 16C10 16 11.7895 22.2609 16.2632 25.7391C20.7368 29.2174 28 32 28 32", false),
            new("M24 11C24 11 22.2105 19.2174 17.7368 23.7826C13.2632 28.3478 6 32 6 32", false),
        },

        // 二维码
        ["qr"] = new IconPath[]
        {
            new("M18 6H6V18H18V6Z", false),
            new("M18 30H6V42H18V30Z", false),
            new("M42 6H30V18H42V6Z", false),
            new("M24 6V18", false),
            new("M42 24H6", false),
            new("M34 30V42", false),
            new("M42 30V42", false),
            new("M26 30V42", false),
        },

        // ---- 录屏（svg/record）----

        // 首页模块：剪贴板（svg/toolbox）
        ["module-clipboard"] = new IconPath[]
        {
            new("M17 7H16H10C8.89543 7 8 7.89543 8 9L8 42C8 43.1046 8.89543 44 10 44H38C39.1046 44 40 43.1046 40 42V9C40 7.89543 39.1046 7 38 7H33.0499H31", false),
            new("M17 4H31V10H17V4Z", false),
        },

        // 首页模块：定时（svg/toolbox）
        ["module-timer"] = new IconPath[]
        {
            new("M24 18A7 7 0 1 0 24 4A7 7 0 1 0 24 18Z", false),
            new("M4 41C4 32.1634 12.0589 25 22 25", false),
            new("M34 43A9 9 0 1 0 34 25A9 9 0 1 0 34 43Z", false),
            new("M33 31V35H37", false),
        },

        // 首页模块：待办（svg/记事本）
        ["module-notes"] = new IconPath[]
        {
            new("M18 8H11C10.4477 8 10 8.44772 10 9V43C10 43.5523 10.4477 44 11 44H39C39.5523 44 40 43.5523 40 43V9C40 8.44772 39.5523 8 39 8H32", false),
            new("M18 13V8H21.9505C21.9778 8 22 7.97784 22 7.9505V6C22 4.34315 23.3431 3 25 3C26.6569 3 28 4.34315 28 6V7.9505C28 7.97784 28.0222 8 28.0495 8H32V13C32 13.5523 31.5523 14 31 14H19C18.4477 14 18 13.5523 18 13Z", false),
        },

        // 首页模块：文件夹映射（svg/文件夹）
        ["module-map"] = new IconPath[]
        {
            new("M5 8C5 6.89543 5.89543 6 7 6H19L24 12H41C42.1046 12 43 12.8954 43 14V40C43 41.1046 42.1046 42 41 42H7C5.89543 42 5 41.1046 5 40V8Z", false),
            new("M14 22L19 27L14 32", false),
            new("M26 32H34", false),
        },

        // 首页模块：最近文件（svg/文档详情）
        ["module-doc"] = new IconPath[]
        {
            new("M39 4H11C9.89543 4 9 4.89543 9 6V42C9 43.1046 9.89543 44 11 44H39C40.1046 44 41 43.1046 41 42V6C41 4.89543 40.1046 4 39 4Z", false),
            new("M17 30L31 30", false),
            new("M17 36H24", false),
            new("M17 12H31V22H17V12Z", false),
        },

        // 首页模块：倒计时（svg/闹钟）
        ["module-alarm"] = new IconPath[]
        {
            new("M23.9998 44.3332C34.1251 44.3332 42.3332 36.1251 42.3332 25.9999C42.3332 15.8747 34.1251 7.66656 23.9998 7.66656C13.8746 7.66656 5.6665 15.8747 5.6665 25.9999C5.6665 36.1251 13.8746 44.3332 23.9998 44.3332Z", false),
            new("M23.7594 15.3536L23.7582 26.3624L31.5305 34.1347", false),
            new("M4 9.00001L11 4.00001", false),
            new("M44 9.00001L37 4.00001", false),
        },

        // 摄像机（切换录屏）
        ["rec-camera"] = new IconPath[]
        {
            new("M4 10H36V38H4Z", false),
            new("M44 14L36 20.75V27.25L44 34V14Z", false),
            new("M17 19L23 24L17 29", false),
        },

        // 录制圆点
        ["rec-dot"] = new IconPath[]
        {
            new("M24 33C28.9706 33 33 28.9706 33 24C33 19.0294 28.9706 15 24 15C19.0294 15 15 19.0294 15 24C15 28.9706 19.0294 33 24 33Z", true),
        },

        // 停止
        ["rec-stop"] = new IconPath[]
        {
            new("M14.5 8C13.8406 8.37652 13.2062 8.79103 12.6 9.24051C11.5625 10.0097 10.6074 10.8814 9.75 11.8402C6.79377 15.1463 5 19.4891 5 24.2455C5 34.6033 13.5066 43 24 43C34.4934 43 43 34.6033 43 24.2455C43 19.4891 41.2062 15.1463 38.25 11.8402C37.3926 10.8814 36.4375 10.0097 35.4 9.24051C34.7938 8.79103 34.1594 8.37652 33.5 8", false),
            new("M24 4V24", false),
        },

        // 暂停
        ["rec-pause"] = new IconPath[]
        {
            new("M16 12V36", false),
            new("M32 12V36", false),
        },

        // 麦克风
        ["rec-mic"] = new IconPath[]
        {
            new("M24 4A8 8 0 0 1 32 12V24A8 8 0 0 1 24 32A8 8 0 0 1 16 24V12A8 8 0 0 1 24 4Z", false),
            new("M10 21V24C10 31.732 16.268 38 24 38C31.732 38 38 31.732 38 24V21", false),
            new("M24 5V11", false),
            new("M16 16H21", false),
            new("M27 16H32", false),
            new("M16 22H21", false),
            new("M27 22H32", false),
            new("M24 38V44", false),
            new("M16 44H32", false),
        },

        // 系统声音
        ["rec-volume"] = new IconPath[]
        {
            new("M24 6V42C17 42 11.7985 32.8391 11.7985 32.8391H6C4.89543 32.8391 4 31.9437 4 30.8391V17.0108C4 15.9062 4.89543 15.0108 6 15.0108H11.7985C11.7985 15.0108 17 6 24 6Z", false),
            new("M32 15C32.6232 15.5565 33.1881 16.1797 33.6841 16.8588C35.1387 18.8504 36 21.3223 36 24C36 26.6545 35.1535 29.1067 33.7218 31.0893C33.2168 31.7885 32.6391 32.4293 32 33", false),
            new("M34.2359 41.1857C40.0836 37.6953 44 31.305 44 24C44 16.8085 40.2043 10.5035 34.507 6.97906", false),
        },

        // 倍速
        ["rec-speed"] = new IconPath[]
        {
            new("M30.2972 18.7786C30.2972 18.7786 27.0679 27.8809 25.5334 29.47C23.9988 31.0591 21.4665 31.1033 19.8774 29.5687C18.2882 28.0341 18.244 25.5019 19.7786 23.9127C21.3132 22.3236 30.2972 18.7786 30.2972 18.7786Z", false),
            new("M38.8492 38.8492C42.6495 35.049 45 29.799 45 24C45 12.402 35.598 3 24 3C12.402 3 3 12.402 3 24C3 29.799 5.35051 35.049 9.15076 38.8492", false),
            new("M24 4V8", false),
            new("M38.8454 11.1421L35.7368 13.6593", false),
            new("M42.5223 27.2328L38.6248 26.333", false),
            new("M5.47737 27.2328L9.37485 26.333", false),
            new("M9.15463 11.142L12.2632 13.6593", false),
        },

        // 裁剪
        ["rec-crop"] = new IconPath[]
        {
            new("M12 4V36H44", false),
            new("M20 12H36V28", false),
            new("M12 12H4", false),
            new("M36 44V36", false),
        },
    };

    /// <summary>创建图标（Viewbox 内 48×48 画布，描边随缩放保持比例）。
    /// brush 为空时跟随按钮前景色；按钮之外（弹窗/面板）请显式传色。</summary>
    public static FrameworkElement Create(string key, double size = 20, Brush? brush = null)
    {
        if (key == "ai-recognize") return CreateAiRecognizeIcon(size, brush);

        var canvas = new Canvas { Width = 48, Height = 48, IsHitTestVisible = false };
        foreach (var p in Data[key])
        {
            var path = new Path
            {
                Data = Geometry.Parse(p.D),
                StrokeThickness = 4,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Stretch = Stretch.None,
                IsHitTestVisible = false,
            };

            if (brush != null)
            {
                // 显式着色（按钮之外的场景：FindAncestor 找不到 Button 会渲染成隐形）
                if (p.Filled) path.Fill = brush; else path.Stroke = brush;
            }
            else
            {
                // 跟随宿主控件前景色（按钮/导航项的选中、悬停状态自动变色）
                var binding = new Binding(Control.ForegroundProperty.Name)
                {
                    RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1),
                };
                path.SetBinding(p.Filled ? Shape.FillProperty : Shape.StrokeProperty, binding);
            }

            canvas.Children.Add(path);
        }

        return new Viewbox
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Child = canvas,
            IsHitTestVisible = false,
        };
    }

    /// <summary>
    /// 用户提供的 svg/ai-recognize.svg：四角取景框 + 粗体 AI 字样。
    /// 该 SVG 的 AI 是 &lt;text&gt; 元素，这里用 TextBlock 以相同字号（17、800 字重）居中渲染。
    /// </summary>
    private static FrameworkElement CreateAiRecognizeIcon(double size, Brush? brush)
    {
        var canvas = new Canvas { Width = 48, Height = 48, IsHitTestVisible = false };
        var bracketPaths = new[]
        {
            "M11 17 V13 a2 2 0 0 1 2 -2 h4",
            "M31 11 h4 a2 2 0 0 1 2 2 v4",
            "M37 31 v4 a2 2 0 0 1 -2 2 h-4",
            "M17 37 h-4 a2 2 0 0 1 -2 -2 v-4",
        };
        foreach (var d in bracketPaths)
        {
            var path = new Path
            {
                Data = Geometry.Parse(d),
                StrokeThickness = 2.4,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Stretch = Stretch.None,
                IsHitTestVisible = false,
            };
            if (brush != null) path.Stroke = brush;
            else path.SetBinding(Shape.StrokeProperty, CreateForegroundBinding());
            canvas.Children.Add(path);
        }

        var label = new TextBlock
        {
            Text = "AI",
            FontFamily = new FontFamily("Segoe UI, Arial, Helvetica, sans-serif"),
            FontSize = 17,
            FontWeight = FontWeights.ExtraBold,
            IsHitTestVisible = false,
        };
        if (brush != null) label.Foreground = brush;
        else label.SetBinding(TextBlock.ForegroundProperty, CreateForegroundBinding());
        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(label, 24 - label.DesiredSize.Width / 2);
        Canvas.SetTop(label, 26 - label.DesiredSize.Height / 2);
        canvas.Children.Add(label);

        return new Viewbox
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Child = canvas,
            IsHitTestVisible = false,
        };
    }

    private static Binding CreateForegroundBinding() => new(Control.ForegroundProperty.Name)
    {
        RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1),
    };
}
