# Pane 质感实现深扒研究报告（只研究，未改码）

> 源码深挖：`D:\Desktop\Pane-main`（GlassPanel.cs / SceneB.cs / Program.cs / Tokens.xaml）。
> 结论先行：**Pane 的质感不是"一个 blur"，是 7 层材质精确堆叠 + 双窗口架构**。

---

## 一、架构真相（和我们完全不同的路线）

```
Pane 的窗口架构（GlassPanel.cs）：
┌──────────────────────────────────────────────┐
│ Input 窗（普通 Win32，接收输入，GDI Region 圆角） │ ← 用户看到的"窗口"轮廓
│  └─ Visual 窗（layered，紧贴 Input 下面）        │ ← Composition 渲染全在这层
│      └─ CompositionTarget(CreateForHwnd)       │
│          └─ SceneB：7 层材质（见下）            │
│  └─ XAML Island（WinUI 控件内容）               │ ← 界面内容
│      └─ SystemBackdrop = Transparent（透明！）  │ ← 内容岛背景全透
└──────────────────────────────────────────────┘
窗口样式：双窗叠放（SetWindowPos 用 HWND_INSERTAFTER 互钉）
DWM：WINDOW_CORNER_PREFERENCE=DO_NOT_ROUND（自己画圆角）
     BORDER_COLOR=无边框、TRANSITION_FORCEDISABLED（无系统过渡）
     IMMERSIVE_DARK_MODE 跟随主题
```

**关键认知**：WinUI 内容岛背景=全透明，**玻璃质感 100% 由 Composition 层手工绘制**——参数还做成了设置项（"玻璃参数（高级）"）。

---

## 二、玻璃材质配方（SceneB.cs，逐层精确数值）

从下到上 7 层（这就是"质感"的全部秘密）：

| 层 | 实现 | 参数（默认值） |
|---|---|---|
| ① **系统桌面模糊** | `Compositor.CreateHostBackdropBrush()`（真实桌面 blur） | 系统默认 |
| ①b **饱和度增强** | 自定义 COM 效果 `CreateSaturation(source, amount, blur)` | **Saturation=1.6**（透出的颜色提亮 60%——"鲜活感"来源！）+ 可选 ExtraBlur 加强模糊 |
| ② **亮度层** | ColorBrush：浅色 `rgba(255,255,255,0.38)` / 深色 `rgba(10,10,12,0.38)` | **LumOpacity=0.38** |
| ③ **着色层** | ColorBrush：浅色 `#F6F6F8 @ 0.42` / 深色 `#1C1C20 @ 0.42` | **TintOpacity=0.42** |
| ④ **外描边** | 1px SpriteShape：深色 `黑 @ 31.5%` / 浅色 `黑 @ 7%` | 框住玻璃轮廓 |
| ⑤ **内高光描边** | 1px SpriteShape + **垂直线性渐变**（上亮下暗） | **Highlight=0.7**（细高光边的来源！） |
| ⑥ **双层阴影** | 两层 DropShadow + 圆角 mask：**远**=y24/blur64/黑32%、**近**=y2/blur8/黑12%（均乘 Shadow=0.7） | **质感厚度感来源** |
| ⑦ **圆角** | GDI `CreateRoundRectRgn`（Input 窗）+ XAML Border | **Panel=20** / Item=12 / Control=10 |

**调参哲学**（Tokens 注释）：`glass-tint-opacity` 着色层、`glass-lum-opacity` 亮度层、`glass-saturation` 饱和、`glass-noise` 噪点（0.035，声明"原生暂未实现"）、`glass-highlight` 高光强度、`glass-shadow` 阴影强度、`glass-extra-blur` 加强模糊——**全可调，深浅各一套**。

---

## 三、为什么我们现在的效果"生硬"（差距逐条）

| 项 | Pane | 轻启现状 | 差距 |
|---|---|---|---|
| 模糊源 | HostBackdropBrush（桌面真糊） | DWM TRANSIENTWINDOW（真糊 ✓） | 平手 |
| **饱和度 1.6** | 有 | **无** | ⭐ 鲜活感差距的主源 |
| 亮度层 38% | 有 | 无 | 通透层次感 |
| 着色层 42% | 精确 | 40%（单层） | 接近 |
| **高光边（内渐变）** | 双描边+渐变 | 单边（不显） | ⭐ 玻璃轮廓感 |
| **双层阴影** | 远柔+近实 | 无（普通窗被裁） | ⭐ 厚度感 |
| 圆角 | 20+GDI region | 20 ✓ | 平手 |
| 噪点 3.5% | 有（占位） | 无 | 小 |

---

## 四、WPF 复刻路线（供拍板）

**方案 A：单窗近似（1~2 天）——推荐先做**
- 模糊：DWM backdrop（已有）✓
- **双描边**：外 Border（细深/浅）+ 内 Border 1px 垂直渐变（上白 25% → 下白 5%）=高光边 ✓ WPF 可画
- **双层阴影**：需要透明窗才能画出窗外交错阴影——**与 DWM blur 冲突（透明窗无 backdrop）**……折中：放弃外阴影，或**透明窗+手动"模糊模拟"**（差）……**或接受 DWM 自带阴影**（普通窗 WindowStyle=SizeBox 带系统阴影？None 窗无）……**阴影是最大技术债**——可用"Input/Visual 双窗"小复刻解决（下方案）
- **亮度层+着色层**：Border 两层叠加（38% 白 + 42% 主题色）✓ WPF 可做
- **饱和度 1.6**：WPF 无 composition effect——**近似方案**：不做（损失 10% 观感）或做"色彩增强 tint"（加饱和色罩）

**方案 B：双窗架构全复刻（3~5 天）——Pane 同款**
- 底层 Visual 窗（transparent layered）：画**阴影 2 层 + 高光边 +噪点**
- 上层内容窗（普通）：DWM backdrop 模糊 + 双色罩
- 饱和度：WPF 没有——**引入 Win2D/WinRT Composition interop**（Windows.UI.Composition interop with WPF via `ICompositorInterop`）——**可行**（WPF 渲染目标接 Composition）但工程量大

**方案 C：Windows App SDK / WinUI 迁移（周级）**——获得原生 SystemBackdrop+AcrylicBrush+所有效果——**不建议近期**

---

## 五、可立即精确复制的"数字"（无论选哪个方案）

- 着色：浅 `#F6F6F8 @42%` / 深 `#1C1C20 @42%`
- 亮度：浅 `白 @38%` / 深 `#0A0A0C @38%`
- 外描边：深 `黑@31.5%` / 浅 `黑@7%`，1px
- 内高光：1px 垂直渐变（上亮下暗），强度 0.7
- 阴影：远 y17/blur45/黑22% + 近 y2/blur8/黑8%（0.7 系数后）
- 圆角：面板 20 / 条目 12 / 控件 10
- 噪点：3.5%（可用 256×256 噪点 PNG 铺贴实现）
- 字体：MiSans（可下载嵌入）+ 排版层级 11/12/14/16/20

---

## 六、结论（给决策）

Pane 的质感 = **"真模糊 + 42% 色 + 38% 亮 + 饱和 1.6 + 双描边高光 + 双层阴影 + 大圆角"** 的精确配方，而且**参数全部做成设置项**（这本身也是产品亮点）。

**建议**：方案 A（单窗近似）先落地"双描边高光+双色罩+参数可调"（1~2 天，观感能到 Pane 的 85%）；阴影/饱和度二期用方案 B 补齐。
