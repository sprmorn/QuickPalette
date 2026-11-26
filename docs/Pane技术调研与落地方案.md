# Pane 源码技术调研 与 轻启落地方案（P0+P1）

> 源码：`D:\Desktop\Pane-main`（WinUI 3 + NativeAOT + C++ 钩子层 `Pane.Native`）。
> 本文记录每个目标功能的**核心实现机制**与**轻启移植方案**（轻启 = WPF + .NET 9，可移植性逐项标注）。

---

## 一、逐项技术细节

### 1. 文件对话框跳转（P0-2）——`Pane.Native/FolderJump.cpp` + `FolderJumpService.cs`

**机制（纯 Win32 消息魔法，无注入无键盘）**：
1. 识别对话框：窗口类 `#32770` + 枚举子控件定位"文件名"编辑框；
2. **跳转 = 往文件名编辑框 `WM_SETTEXT` 写 `目标目录\`（尾斜杠=显式目录），再 `WM_COMMAND IDOK (BN_CLICKED)`** ——系统对话框把它当"导航"消费（等价于地址栏输入回车）；
3. 轮询等待导航完成（编辑框文本变化 / 找到 `SHELLDLL_DefView` 下的 `DirectUIHWND`/`SysListView32` = 视图就绪），**然后把原文件名写回**（还原用户预填值）；
4. 健壮性三件套：`SendMessageTimeout(SMTO_ABORTIFHUNG)` 防挂死；**完整性级别检查**（目标进程 integrity ≤ 自己才能操作）；自动模式下校验"文件名未被用户改动+仍在前台"才跳。
5. 全程不用剪贴板、不发全局按键（注释里特意强调）。

**轻启移植**：🟢 纯托管可做（P/Invoke EnumChildWindows/SendMessageTimeout）；Ctrl+G 全局热键用现成 HotkeyService；"资源管理器当前目录"= `IShellWindows`/`IShellBrowser`（COM）枚举 Explorer 窗口取路径。工作量 ≈1 天。

### 2. 定时关机（P0-3）——`PowerTimerService.cs` + 命令解析

**机制**：`PowerTimerService(TimeProvider, Func<PowerAction,Task> execute)` ——**计时器与执行器注入**（可单测、永不误触电源）；提醒+到期双 `ITimer`，generation 计数防重入；范围校验 1 分钟~24 小时；Cancel/Postpone；事件通知托盘与提醒窗。执行器实现在宿主层（shutdown 命令/电源 API）。自然语言"30分钟后关机/23:30睡眠"在启动器解析层（规则解析）。

**轻启移植**：🟢 极简——命令模式加 `>关机 30分钟后`/启动器直通解析（正则：数字+单位/绝对时间）+ `Process.Start("shutdown.exe","/s /t N")`（关机/重启/睡眠 `/h`）+ 倒计时提醒窗（复用提示卡）。工作量 ≈0.5 天。

### 3. 剪贴板历史（P1-7）——`Services/Clipboard/*`（约 20 个文件，Pane 的重头）

**机制要点**：
- 监听：`IClipboardCapturePlatform` 平台接口（消息层与业务解耦）；**两段式读取** `Metadata()`→`Read()`（先轻量元数据后重内容，呼出/记录不卡）；
- **排除机制**：`ExcludedPrograms`（程序名匹配）+ 识别密码管理器"不进历史"标记（`CF_CLIPBOARD_VIEWER_IGNORE` 类）；
- 存储：`ClipboardStorage/DataStorage`（本机持久化、缩略图单独存 `ClipboardThumbnail`、崩溃恢复 `StorageRecovery`）；`RichFormats` 保留富格式（RTF/HTML）；
- 粘贴：`PasteTransfer`（**不抢焦点**：定位来源输入框 SendPaste）；`Shift+Enter` 纯文本粘贴；
- 图片像素处理 `ClipboardPixels`、来源程序图标 `ClipboardHistory.SourceIcon`。

**轻启移植**：🟡 中等（2~3 天）。监听复用链接助手的 `ClipboardLinkMonitor`（WM_CLIPBOARDUPDATE）扩展为通用捕获；存储用 JSON+文件（图存 PNG）或 SQLite；**密码排除**照抄"程序名排除+viewer-ignore 格式"；呼出面板复用现有卡片/面板视觉。第一版做"文字+图片+搜索+固定+纯文本粘贴"，文件列表与 RTF 富格式后置。

### 4. 超级面板（P1-8）——`SelectionService.cs` + `Pane.Native/Selection.cpp`

**机制**：选区读取 = **模拟 Ctrl+C（SendInput）→ 读剪贴板 → 还原原剪贴板**（`PaneClipboardRestore`/`SavedData` 快照，含多格式 CF_UNICODETEXT/HDROP/DIB/PNG）；失败重试（Sleep(25) 多轮）；`SelectionLog` 诊断；触发 = 鼠标侧键（XButton）长按（`PanelKeyRouter`/`PanelKeys.cpp` 路由）；全屏程序不触发。

**轻启移植**：🟢 中等偏易（2 天）。SendInput 模拟 Ctrl+C + 剪贴板快照还原是纯托管可做（轻启已有剪贴板访问）；触发键建议**长按鼠标侧键**照抄+备选双击 Ctrl；动作卡复用链接卡片风格（翻译/润色/搜索/OCR/复制）。全屏检测 = `GetForegroundWindow`+borderless 判定（置顶窗口已有类似）。

### 5. 批量重命名（P1-9）——`Rename/BatchRenamer.cs`

**机制**：`RenameRule`（Kind=Replace/Regex…+Enabled 开关）规则**叠加**；`PreviewAsync` 高亮变更（返回 RenamePreview）、**冲突/非法检测**（sources/targets HashSet、`RenameIssue.BadPattern`）；`Move(Before,After,RestoresOriginal)` 事务清单（失败回滚）；预设可存。

**轻启移植**：🟢 易（1~2 天）。纯托管零风险；UI= 工具箱新窗口（规则列表+文件列表+高亮预览+执行）。可顺带接入"预览窗"看图。

### 6. AI 动作（P1-11）——`Services/Ai/*`

**机制**：`AiProtocol/AnthropicProtocol` 双协议（OpenAI 兼容/Anthropic）；`Utf8JsonWriter` 构造请求、`stream:true` SSE 流式；`SecretStore` = **直接 P/Invoke `CryptProtectData/CryptUnprotectData`（DPAPI CurrentUser）**存 Key（不引 NuGet、无明文临时文件）；多服务商多模型切换、代理、思考程度。

**轻启移植**：🟢 易（2 天）。HttpClient+SSE 解析、DPAPI 同款；入口先挂两处：OCR 结果面板"翻译/润色"、超级面板文字动作；设置·工具箱配 Key。

### 7. 视觉借鉴（能力模块化 + 钉住首页）

- **能力卡片化**（设置→能力）：每能力一张卡 = 图标+标题+一句话说明+开关+「搭配用法」链接；停用即隐藏左侧导航项。→ 轻启工具箱页改造为同款卡片（已有 U盘/链接小助手卡基础，风格延续）。
- **启动器首页**：最近使用 + 固定（钉住）两区；`Ctrl+K`/右键上下文菜单（固定/打开位置/管理员运行）；底部操作提示行（Enter/Tab/Ctrl+Enter 说明）；结果上方动作条+`Alt+数字`。
- **磨砂玻璃参数**（README 风格描述）：大圆角、细高光边、柔和阴影、跟随系统深浅色——与轻启官网令牌一致，产品内窗体可统一套用。

---

## 二、轻启实施计划（工具箱归置）

| 功能 | 归置 | 工作量 | 风险 |
|---|---|---|---|
| P0-1 启动器首页（最近+钉住+Ctrl+K） | 启动器主窗 | 0.5 天 | 低 |
| P0-2 文件对话框跳转 Ctrl+G | 工具箱 | 1 天 | 中（多应用对话框兼容）|
| P0-3 定时关机（自然语言） | 工具箱 | 0.5 天 | 低 |
| P0-4 复制即附件 | 启动器 | 0.5 天 | 低 |
| P0-5 Alt+数字 + 底部提示行 | 启动器 | 0.5 天 | 低 |
| P0-6 免管理员安装+自动更新 | 安装/发布 | 1~2 天 | 中（索引 Worker 降权联动）|
| P1-7 剪贴板历史 | 工具箱 | 2~3 天 | 中（存储/排除/粘贴焦点）|
| P1-8 超级面板 | 工具箱 | 2 天 | 中（选区读取兼容性）|
| P1-9 批量重命名 | 工具箱 | 1~2 天 | 低 |
| P1-10 能力模块化视觉 | 设置 | 1 天 | 低 |
| P1-11 AI 动作 | 工具箱 | 2 天 | 低 |

**合计 ≈12~15 天**；建议顺序：P0-1→P0-3→P0-4→P0-5→P0-2→P1-10→P1-9→P1-7→P1-8→P1-11→P0-6（自动更新/安装放最后连发布）。

---

## 三、SVG 图标清单（工具箱新功能，请下载）

> 沿用 iconfont 48×48 描边风格，放 `svg\toolbox\`（命名随意，我对号入座）：

| 语义 | 用途 | 建议图形 |
|---|---|---|
| **剪贴板** | 剪贴板历史 | 剪贴板+时钟/列表 |
| **批量重命名** | 批量重命名 | 铅笔+多文件/标签 |
| **文件跳转** | 对话框跳转 | 文件夹+箭头跳转 |
| **定时关机** | 定时关机 | 电源+时钟 |
| **AI** | AI 动作 | 星星魔法/机器人 |
| **超级面板** | 超级面板 | 光标+浮出卡片（或"侧键鼠标"） |
| （可选）**钉住** | 启动器首页固定 | 图钉（已有 pin 可复用则免） |
| （可选）**能力/模块** | 设置·能力页 | 拼块/开关模块 |

> 备注：AI 若想区分"翻译"再加一枚"文/A"翻译图标。
