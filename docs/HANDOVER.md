# 轻启 QuickPalette · 对话交接文档（HANDOVER）

> 本文档供新对话接续项目使用。整理自 2026-11-27 的约 183 轮开发对话。
> 仓库：https://github.com/sprmorn/QuickPalette ｜ 本地：`D:\Desktop\轻启`

---

## 一、项目概览

- **轻启 QuickPalette**：WPF/C#/.NET 9 Windows 启动器。品牌：春晨制品 Made By SprMorn，口号 "Make It Easily"。
- TFM `net9.0-windows10.0.22621.0`；xunit 测试 552（46 Screenshot + 165 Domain + 297 Infrastructure + 44 AI）。
- 安装包：Inno Setup（`build\轻启-installer.iss`，ISCC 在 `C:\Users\Lenovo\AppData\Local\Programs\Inno Setup 6\ISCC.exe`）。
- 数据目录 `%APPDATA%\QuickPalette`（settings.json camelCase、usage.json、pinned.json、home-todo.json、home-countdown.json、home-folders.json、clipboard-history.json、clipboard-images\、logs\）。
- 竞品参照：Pane（https://github.com/LBEILC/Pane，源码 `D:\Desktop\Pane-main`）。官网 https://sprquick.pages.dev/，宣传片 `D:\Desktop\宣传片\轻启宣传片_v2.mp4`。

## 二、用户工作规则（重要，务必遵守）

1. **SVG 图标一律由用户提供**（用户从 `D:\Download\*.svg` 拷入 `svg\home\`、`svg\toolbox\`，映射进 `ToolbarIcons.cs` 键）。**禁止画 emoji 图标**（用户多次严厉强调"丑陋的 Emoji"）。
2. **GitHub 推送仅在用户明确要求时执行**（不主动 push）。
3. **每个版本的固定流程**：
   - 杀掉所有 `QuickPalette*` 进程（单实例锁 `Local\QuickPalette-Lenovo` 会挡测试）
   - `dotnet test QuickPalette.sln`（期望 552 全绿）
   - `git add -A` + 中文描述性 commit
   - `& 'D:\Desktop\轻启\build\publish.ps1' -Version X -SelfContained -Installer`（自动同步 csproj 版本）
   - 交付 `dist\轻启-Setup-X.exe`
4. **版本号规则（2.0.0 起生效，用户 2026-11-28 定，务必遵守）**：格式 **2.0.0.x 四位**，从左往右——
   - 第 1 位：非常重要的大版本功能更新才进位；
   - 第 2 位：加了一个小功能即算一个版本（进位）；
   - 第 3 位：修复问题时**往前加**；同一类/同一模块的多个修复**保持不变**；
   - 第 4 位（X）：每次修复时给一个**随机数或有寓意的数列**（用于记忆），如 2.0.1.410（410=测试门数字）。
   - 例：一次小功能=2.1.0.x；三连修同一模块=2.0.1.101 / 2.0.1.202 / 2.0.1.303；新模块修复=2.0.2.x。
4. **验证纪律**（用户要求"截图铁证"）：
   - `--home-shot` / `--home-shot-query=KEYWORD` 钩子渲染 `%TEMP%\qp_home_shot.png`（注意：钩子渲染后会 Shutdown；渲染是内容层，**不含 DWM blur/影子窗等合成层**——合成效果必须 `CopyFromScreen` 真机截屏）
   - 像素分析验证（颜色占比/角部桌面色占比等硬数据，比"看图"可靠）
   - apiprobe（`build\apiprobe`）做 STA 窗口冒烟/逻辑测试
5. **验证门**：打包前用 grep 确认关键改动真的在源码里（本对话多次"edit 失败但照常打包"漏包，验证门后根治）。**流程顺序必须是：edit → grep 验证 → build → test → commit → package**；edit 失败时禁止继续。
6. 用户真机测试、中文截图快速反馈、直接指出问题；期待诚实根因分析+证据，厌恶"应付了事"。
7. UI 风格：深浅主题自适应（DynamicResource 主题键）、无 emoji、字体不小于 11、留白充足、"不遮挡、不抢占视线"。
8. **PS5.1 编码坑**：C# 文件绝不能不带 `-Encoding UTF8` 过 `Get-Content`/`Set-Content`（会毁掉中文字面量，曾导致文件损坏靠 git 恢复）。
9. edit 工具有 read-lapse 限制：改文件前必须先 read（本对话因此反复漏改，务必遵守流程 5）。
10. PS here-string 在 `-replace` 参数内会炸语法；多文件替换用 `[regex]::Replace` + `[IO.File]::WriteAllText(UTF8 no BOM)`。

## 三、已完成实施（截至 v1.8.94）

### P0（Pane 竞品吸收，全部完成）
- 启动器首页瀑布模块矩阵：应用/待办/倒计时/剪贴板/最近截图/文件夹映射/常用文件夹（设置可开关、开关自动收起）。模块构建在 `MainWindow.Home.cs`。
- 文件对话框跳转 Ctrl+G：`FolderJumpService`（ComboBoxEx32 SETTEXT + CBN_EDITCHANGE + BM_CLICK）、`FolderJumpPicker` 多窗口选择器（失焦不自动关，Esc/点选关；Topmost 盖模态框）。
- 定时关机（PowerTimer，中文数字/半）、复制即附件（link 直达+DeepSeek/百度/抖音）、查询动作条 Alt+1~4、设置全量同步（HotkeyRecorder、CountdownAddWindow 主题对话框等）。

### P1-7 剪贴板历史 → **超级中转窗**（Alt+V，完成度高）
- `ClipboardHistoryStore`（text/files/image 三类、图片存 PNG 缩略、60s 去重、200 条上限、固定不裁剪）。
- `ClipboardHistoryWindow`：搜索/文字图片文件筛选/点击=**直接粘贴到呼出前的窗口**（内容→剪贴板→SetForegroundWindow→SendInput Ctrl+V）/右键菜单（打开/打开位置/固定/删除）/左上角钉住（失焦不关）/标题栏拖动/拖文件入面板。
- **拖拽暂存坞**（右下角"拖动到此处暂存至中转站"，上传 SVG 图标）：`DropDockWindow`+`DragDockWatcher`。关键经验：**WM_DROPFILES（DragAcceptFiles）是唯一稳定接收方式**（WPF OLE 拖放对该窗形态失效）；拖动检测用 **WH_MOUSE_LL 低级鼠标钩子**（GetAsyncKeyState 在 OLE 拖动期间误报松手）；窗口常驻右下角（Opacity/Visibility 切换，不移动——移动窗口会让拖放命中失灵）。
- 防重复条目：`ClipboardWriteGuard` 自写抑制（写剪贴板前 Suppress、监听器扫描时 Consume）。
- 设置卡「超级中转窗」：启用、呼出热键（HotkeyRecorder）、暂存坞开关、排除程序（可视化选择：运行进程下拉/浏览 exe）。

### 磨砂玻璃质感（Pane 全配方，1.8.60→1.8.85 稳定）
- **最终配方（像素实证三指标全绿）**：
  - `SetWindowCompositionAttribute(ACCENT_ENABLE_ACRYLICBLURBEHIND)` + **`GradientColor = 0x00FFFFFF`（A=0）**=纯 blur 无 tint（blur 与 tint 解耦；tint 是矩形会从圆角溢出=直角残块根因，A=0 即无）
  - 窗口=**透明窗（AllowsTransparency=True）**（accent 对普通窗不渲染）
  - 圆角=Border CornerRadius=**8**（与 Win11 系统弧吻合——20px 内容弧与 8px 系统弧之间的环=blur 矩形=直角观感）
  - 色罩 `BgGlass`：深 `#BF111113`(75%)、浅 `#59FBFBFC`(35%)；深色小标签提亮 `TextDim=#FFFFFF`/`TextDim2=#E8E8E8`
  - `GlassShadowWindow` 影子窗（Pane 配方双层阴影+渐变高光边+3.5% 噪点，跟随主窗、WS_EX_NOACTIVATE）
- **Win10/11 自适应**：Win10（build<22000）自动纯色（ApplyTheme 里把 BgGlass 覆盖为 BgWindow 实色）；Win11 自动玻璃。
- **坑清单（实证）**：DWM SYSTEMBACKDROP 对此窗口形态"返回 true 但不渲染"（假成功）；accent 必须配透明窗；`GlassFrameThickness=-1` 是 DWM backdrop 的必需（我们最终用 accent）；SetWindowRgn/WindowChrome/DWMWCP_ROUND 都裁不动 accent 合成层；透明窗+accent 黑边=tint=黑（GradientColor=0 的 1.8.60 时代）；WindowChrome 残留在透明窗=直角。

### 首页布局留白战役（1.8.86→1.8.94，未完全收官）
- `FitHomeHeight`：ScrollViewer `Extent-Viewport` 差值精确校正窗口高度（上限 680），含日志。
- 瀑布两列动态平衡：模块按 Measure 高度贪心放"矮列"（`MainWindow.Home.cs` 分配段）。
- `ResultsAreaGrid.Row1`（ResultsList 的 * 行）空态收起：`Height=0` + `Visibility=Collapsed` 双保险（1.8.94）。
- **⚠️ 未验证闭环**：用户报告"页脚提示条正上方有一条固定空白横条（绝对固定、不随滚动、盖住内容、疑似置顶的废弃占位控件）"。用户专业诊断方向：空 RowDefinition/DockPanel.Bottom 空容器、ZIndex+Canvas、WindowsFormsHost 互操作边、Popup/Adorner 残留。1.8.94 双保险收起待用户验证；若仍在，下一步按用户给的方向排查（**注意用户特别提醒：不要误删底部黑色快捷键栏**）。
- 附：对话中段模型出现过两次"思考循环乱码"（无限叹号），用户因此决定开新对话。

## 四、P1 待做（新对话主线）

1. **超级面板**（选中即处理：模拟 Ctrl+C+剪贴板还原、侧键触发）
2. **批量重命名**（规则叠加+预览+回滚，Pane BatchRenamer 参照）
3. **AI 动作**（DeepSeek API、DPAPI 存 Key、入口挂 OCR 面板/超级面板）
4. （可选）P0-6 免管理员安装+自动更新；CHANGELOG 汇总/GitHub 推送（等用户指令）

## 五、关键文件地图

| 文件 | 职责 |
|---|---|
| `src\QuickPalette.App\MainWindow.Home.cs` | 首页构建、全部模块、ModuleCard、FitHomeHeight、瀑布平衡 |
| `src\QuickPalette.App\MainWindow.xaml(.cs)` | 根布局（RootGrid：搜索/ResultsAreaGrid/页脚）、UpdateEmptyState |
| `src\QuickPalette.App\Services\Backdrop.cs` | 磨砂配方（accent A=0 + Rgn/圆角逐） |
| `src\QuickPalette.App\Services\GlassShadowWindow.cs` | 影子窗（阴影/高光/噪点） |
| `src\QuickPalette.App\Services\DropDockWindow.cs` | 拖拽暂存坞（WM_DROPFILES+WH_MOUSE_LL） |
| `src\QuickPalette.App\ClipboardHistoryWindow.xaml(.cs)` | 超级中转窗 |
| `src\QuickPalette.Infrastructure\Storage\ClipboardHistoryStore.cs` | 中转窗数据 |
| `src\QuickPalette.App\Themes\DarkTheme.xaml`/`LightTheme.xaml` | 主题键：BgGlass/BgLum/TextDim/TextDim2/CardBgBrush/ChipBgBrush/GlassHighlight |
| `src\QuickPalette.App\Screenshot\ToolbarIcons.cs` | SVG 图标键（含 ui-upload/ui-pin/ui-close） |
| `build\apiprobe\Program.cs` | 冒烟/渲染验证（被反复重写） |
| `tools\QuickPalette.SemanticPoc\README.md` | 阶段 5 内容语义检索可行性 POC（独立命令行，不参与主解决方案/安装包；结论未产品化） |
| `docs\Pane质感实现研究.md` | Pane 7 层材质拆解 |
| `docs\Pane技术调研与落地方案.md` | P0/P1 计划表 |

## 六、版本里程碑（本轮区间）

- 1.8.41 超级中转窗 MVP → 1.8.55 安装器 AppMutex 强关（升级跑旧代码根因）→ 1.8.60 磨砂首发 → 1.8.75 accent+透明窗定型 → 1.8.80 完美配方（A=0 纯 blur）→ 1.8.84 圆角弧吻合 → 1.8.85 标签提亮 → 1.8.86–1.8.94 首页留白战役（1.8.90 曾误收行致首页全没、1.8.91 紧急回归修复）。

## 七、关于"导出全部对话"

- 本运行时（DeepSeek Harness Web GUI）**没有暴露对话导出 API 给我**；GUI 界面是否有导出功能请在会话菜单/设置中查找（常见位置：会话标题旁"⋯"菜单或设置里的"导出/下载"）。
- **替代方案（足够用）**：本 HANDOVER + `git -C 'D:\Desktop\轻启' log` 提交历史（每次提交信息都很详尽=完整实施日志）+ 本目录 `docs\` 下的研究文档。
