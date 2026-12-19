<p align="center">
  <img src="logo.png" width="96" alt="轻启 QuickPalette logo">
</p>

<h1 align="center">轻启 QuickPalette</h1>

<p align="center">
  <b>Make It Easily</b> · Windows 快捷启动器 + 截图录屏工具箱<br>
  本地优先、无账号、无云依赖 · <a href="https://sprquick.pages.dev/">官网</a> · <a href="https://github.com/sprmorn/QuickPalette/releases">下载</a>
</p>

---

托盘常驻、全局热键（**默认 `Alt+S`**）唤起命令面板：中文/拼音/别名秒搜应用、文件与系统组件，回车即开；内置截图标注、录屏、文字识别（OCR）、扫码取字、AI 图像动作、文档预览、超级中转窗、U盘/链接小助手与置顶窗口等一整套随身工具。

> 📖 **第一次使用？** 安装后启动会自动打开「使用提示」——内置 11 屏官方演示（GIF 动图+动画），随时可从托盘菜单「使用提示」或主面板 `F1` 再看。

## ✨ 核心特性

### 🔍 搜索内核（每个键都是毫秒级）
- **应用聚合**：Win32 / UWP / 便携 exe 统一索引，拖拽导入、运行中捕获、开始菜单导入三方式入库
- **文件搜索**：Windows Search 即时结果 + 自建索引兜底（FileIndexWorker 读 NTFS USN 变更日志增量维护），13 种文件类型默认可搜
- **中文增强**：全拼、首字母、词组匹配、别名与自定义关键词（`wx` → 微信，`vscode` → Visual Studio Code）
- **系统组件直达**：120+ 系统工具/控制面板项/管理控制台/ms-settings 设置页/系统文件夹，中文名/英文名/命令名/拼音都能搜
- **命令解析器**：关闭进程、定时关机（自然语言"30分钟后关机"）、打开 URL、Windows 命令、计算、翻译、剪贴板管理……
- **网络搜索**：搜索框内关键词 + `Tab` 切网络搜索模式，`Alt+1~4` 直达多引擎

### 👀 预览体系
- 5 类预览（图片/文本/PDF/Office/视频）+ 独立预览窗，**搜索时随选中自动弹出**
- 方向键翻页、`Ctrl+1~5` 切换格式、预览状态记忆（窗口位置/缩放/页面）

### 🖥️ 截图与录屏工具箱（`Alt+D`）
- 框选截图 + 圈点/勾画/文字/马赛克标注、**长截图**、**录屏**（区域、麦克风/系统声独立开关、裁剪倍速，FFmpeg 内嵌免装）
- **OCR 文字识别**：双引擎（系统 OCR + PaddleOCR 本地推理），表格/代码识别导出 Markdown/Excel
- **扫码取字**：扫描屏幕二维码/条码
- **AI 图像动作**：智能裁边、去除干扰、表格识别、水印去除、背景处理、放大修复，支持 `actions.json` 自定义动作

### 🗂️ 效率工具
- **超级中转窗（`Alt+V`）**：剪贴板历史 + 文件中转基地，条目一键复制/固定/删除/粘贴回原窗口
- **拖拽暂存坞**：把文件/文字拖到屏幕边缘暂存，跨窗口搬运；**无常驻形态**——只在拖动时出现、用完即毁（零钩子零隐藏窗）
- **文件对话框跳转（`Ctrl+G`）**：任意打开/保存对话框秒切到资源管理器所在目录
- **置顶窗口（`Alt+F`）**、**U盘小助手**（插入即弹、一键打开/安全弹出）、**链接助手**（复制链接即现，直达浏览器/腾讯会议/邮箱）
- **首页模块**：最近文件（搜索过/点开过）、快捷工具、应用、待办、倒计时、剪贴板、最近截图/录屏、文件夹映射、常用文件夹，均可开关

### 🤖 AI 助手（可选，默认关闭）
- **设置 → AI 助手**：填写 DeepSeek API Key（Windows DPAPI 加密，不写设置 JSON）、接口地址与模型；支持测试连接。DPAPI 保护静态存储，请求时解密后的 Key 会在当前进程内存中使用
- **OCR 结果窗「AI 解读」**：解释内容 / 整理要点 / 翻译成中文；发送前可查看原文，支持复制回复与取消请求
- **超级中转窗文字条目「AI」按钮 / 右键「AI 处理…」**：总结要点 / 翻译成中文 / 改写润色；只处理你点选的单条，不批量发送历史
- **轻量上下文提问**：主面板查询动作条「AI 提问」或 `>ai 你的问题`；可勾选当前剪贴板文本、前台应用（进程名 + 窗口标题）、最近 OCR 文本，逐项可见可取消；单轮、不保存历史
- **AI 回复 Markdown 渲染**：OCR、剪贴板、上下文、文档等 AI 窗口都以渲染后的 Markdown 展示（标题/列表/粗体/代码块/表格等），不再显示原始标记；「复制 Markdown」复制原文
- **AI 找文件**：主面板查询动作条「AI 找文件」或 `>find 上周改过的 pdf 报告`；只按文件名/扩展名/修改时间/目录/路径筛选，常用时间类型规则离线解析，复杂描述由 DeepSeek 返回 JSON 条件，结果由本地索引返回；多个文件名关键词默认按模糊线索匹配（命中越多越靠前；可勾选「所有关键词都必须匹配」收紧）。解析后可展开「调整筛选条件」直接改关键词/类型/时间/路径/仅文件夹再搜。结果列表**单击文档即可在窗口旁预览**（复用主界面预览），双击打开；不读文件正文、不自动打开/移动文件；当前 USN 索引不保存文件大小，大小筛选会明确提示不支持
- **AI 文档解读**：预览窗口点「AI 解读」；支持 txt/md/docx/xlsx/pptx/pdf（文本模式），可总结全文、提取关键要点或自由提问。只有点击发送才上传；单次最多前 20,000 字，超出显式截断，不扫描其他文件、不做全盘内容索引
- **AI 看图（DeepSeek 视觉，复用已有 DeepSeek API Key）**：设置 → AI 助手 开启「AI 看图」；看图固定使用 `deepseek-flash`（DeepSeek V4.1 Flash 原生多模态），与文本共用 API Key 和接口地址，无需第二套 Key。截图 OCR 结果窗点「AI 看图」后先在本机压成 JPEG 并展示缩略图、尺寸、模型名；只有点击「发送截图给 DeepSeek」才上传当前这一张图。可解释截图、提取表格为 Markdown、翻译界面文字或自由提问；单图、单轮、不保存历史。图片与文本一样按 DeepSeek token 用量计费（不是免费额度；图像 token 每张上限约 1024，实际以账单为准）
- **截图 AI 翻译**：截图工具栏翻译按钮（Ocr 旁）→ 本机 OCR 识别并保留原文字位置 → 只把识别到的文字块发送给 DeepSeek 文本模型翻译成简体中文（不上传截图）→ 译文覆盖在原文字对应位置。支持「复制译文 / 复制原文 / 显示原文与译文切换 / 重新翻译 / 清除」；选择工具下点击单段译文复制该段；复制、保存、钉图得到的图片都包含当前显示的译文。只支持当前 OCR 能识别的文字（以英文等拉丁文字为主）；不保存历史
- **隐私边界**：只有点击发送时才上传本次 OCR、单条剪贴板文本、你勾选的上下文、你主动打开并点击发送的单份文档（前 20,000 字），或你点击 OCR 结果窗「AI 看图」并确认发送的当前截图（DeepSeek 视觉）；截图翻译点击翻译按钮时只发送识别到的文字块，不上传截图；OCR/剪贴板/上下文超过 12,000 字显式截断并提示；AI 找文件只把查询词、当前时间与目录别名发给 DeepSeek（本地规则能解析时不发请求），不发送真实目录路径、文件列表或文件内容；不自动上传整份剪贴板历史、截图原图、文件索引或文档内容

### 🎨 质感与主题
- Pane 级通透磨砂玻璃（accent 材质+主题色罩+高光描边+噪点影子），深/浅/跟随系统三主题
- 干净圆角卡片（背景快照+位图 alpha 楔形补片，四角零残边）

## ⌨️ 快捷键一览

| 快捷键 | 功能 |
|---|---|
| `Alt+S` | 唤起/隐藏主面板（默认值，可在设置中录制修改） |
| `Alt+D` | 截图工具箱 |
| `Alt+V` | 超级中转窗 |
| `Alt+F` | 置顶当前窗口 |
| `Ctrl+G` | 文件对话框跳转到资源管理器目录 |
| `F1` | 打开使用提示 |
| `Ctrl+1~5` | 预览格式切换 / `Alt+1~4` 网络搜索直达 |

## 💻 系统要求

- Windows 10 / 11 x64
- 运行：.NET 9.0 Desktop Runtime（**自包含版无需安装**）
- 开发/构建：.NET 9.0 SDK，见 [CONTRIBUTING.md](CONTRIBUTING.md)

## 📥 下载安装

- **安装包**：到 [Releases](../../releases) 下载 `轻启-Setup-x.y.z.exe`（图标即产品 logo），按向导安装
- **绿色版**：下载 `轻启-x.y.z.zip` 解压直接运行 `QuickPalette.App.exe`
- **从源码构建**：见下文「构建与测试」

## 🗃️ 目录结构

```
src/
  QuickPalette.App/            WPF 表现层（命令面板、设置、向导、托盘、热键、截图/录屏/预览/中转窗）
  QuickPalette.Application/    应用层（事件总线、用例编排）
  QuickPalette.Domain/        领域层（模型、契约、搜索/过滤/拼音引擎，零 UI 依赖）
  QuickPalette.Infrastructure/ 基础设施（JSON 存储/迁移/备份、扫描器、启动器、图标、文件索引）
  QuickPalette.FileIndexWorker/ 文件索引工作进程（提权，读 USN 变更日志建全盘文件索引）
  QuickPalette.PreviewHost/    文档预览宿主进程（含 x86\ 32 位宿主，承载系统预览处理器）
  QuickPalette.Plugins.Sdk/    插件 SDK（契约与清单）
tests/                         xunit 单元测试（Screenshot / Domain / Infrastructure，共 410 项）
demo/                          使用提示演示网页（index.html + GIF 动图，随包安装）
svg/                           UI 图标源文件（iconfont 风格 48×48，映射进 ToolbarIcons.cs）
tools/                         UsnDiag、ParseTest、catalog-gen（系统组件目录生成器）
build/                         打包脚本（publish.ps1、Inno Setup 安装脚本）
docs/                          设计文档、技术调研、交接文档、Release 说明
```

## 🔧 构建与测试

```powershell
dotnet build QuickPalette.sln -c Release
dotnet test QuickPalette.sln -c Release     # 期望 410 全绿
```

运行主程序：`dotnet run --project src\QuickPalette.App`

## 📦 打包发布

```powershell
pwsh -File build\publish.ps1 -Version x.y.z.w -SelfContained -Installer
```

**版本号规则（2.0.0 起）**：`主版本.小功能.修复组.记忆数` 四位——第 1 位重大功能、第 2 位小功能、
第 3 位修复（同类/同模块修复不进位）、第 4 位为便于记忆的数字或数列（如 `2.2.1.750` 的 750
即闪烁周期毫秒数）。历史版本号沿用三位语义化版本。

## 🏗️ 架构速览

- 分层：`App → Application → Domain ← Infrastructure`，Domain 零 UI/Windows 依赖，可单测
- 存储：`apps.json` / `settings.json` / `usage.json` / `pinned.json` 等，原子写 + 自动备份轮转 + schema 迁移
- 搜索：匹配维度分层（精确 > 前缀 > 子串 > 拼音全拼 > 首字母 > 别名），层内按收藏/使用频率/最近使用（指数衰减）排序
- 文件索引：FileIndexWorker（提权）读 USN 变更日志增量维护，主进程按版本号热加载，可随时关闭
- 玻璃质感：accent acrylic + 主题色罩 + 影子窗 + 四角背景快照补片（详见 docs\Pane质感实现研究.md）
- 拖拽暂存坞：FindWindow("SysDragImage") 轮询按需建窗/用完即毁，无全局钩子、无常驻窗口

## 🔒 数据与隐私

- 全部数据保存在本机 `%APPDATA%\QuickPalette\`（应用列表、设置、使用统计、图标缓存、索引、日志、备份）
- 无账号、无遥测、无云依赖；卸载/清除删除该目录即可
- 游戏友好：不装全局鼠标钩子、不留常驻隐藏窗（拖拽暂存坞为按需形态），避免反作弊误判

## 🤝 参与贡献

欢迎 Issue 和 PR，见 [CONTRIBUTING.md](CONTRIBUTING.md)。更新历史见 [CHANGELOG.md](CHANGELOG.md)，
2.0 版本综述见 [docs/RELEASE-2.0.0.md](docs/RELEASE-2.0.0.md)。

## 📄 开源许可

本项目基于 [MIT License](LICENSE) 开源。你可以自由使用、修改、分发（包括商用），只需保留版权与许可声明。

<p align="center">春晨制品 Made By SprMorn · 反馈邮箱 sprmorn666@qq.com</p>
