# AI 0.5 打磨 + AI 0.6 单文档助手验收说明

版本：**2.12.0.564**；补充 **2.13.0.564**：AI 找文件结果单击预览；修复 **2.14.0.565**：自然语言多关键词改为模糊线索；修复 **2.14.1.565**：xlsx 预览闪退。

本轮依据 ChatGPT 评审逐项评估后的结论实施：只做低风险打磨和单文档助手；不采用 Provider 工厂、统一任务接口、多轮会话、统一意图路由、工作记忆和语义搜索产品化。

## 一、AI 0.5 打磨

### 1. 复用 HttpClient
- `AiChatService` 共享一个 `HttpClient`（`SocketsHttpHandler`，`PooledConnectionLifetime=5min`，`Timeout=Infinite`，超时由 DeepSeekChatClient 的 linked CTS 控制）。
- 不再每个 AI 请求 new/Dispose 一个连接池。补充测试：注入的 HttpClient 在 DeepSeekChatClient.Dispose 后仍可复用。

### 2. 文件查询评测集与解析修正
- 新增 `FileQueryEvaluationTests`，30 条真实表达用例（中文口语/题尾问法、中英混合、时段词、相对月份、上上周、日期范围、内容意图、大小不支持），全部通过。
- 修正：
  - 填充词：有哪些/哪些/哪个/什么/有没有、下午/上午/晚上/凌晨/左右/最新。
  - 时间段：`今年三月`、`去年十二月`、`上上周`、`上上个月`、带“内/里”的最近 N 天。
  - 时钟时间（`10:30`、`10点`）不作为文件名关键词；当前只按日期范围筛选，不按具体时刻过滤。
  - 日期范围（`2026-11-01到2026-11-07`）、`之后/之前`等模糊表达判定为本地不确定，交回模型；模型不可用时才回退本地规则/原查询关键词。
  - `最新` 归入排序含义填充词：只做类型筛选并按修改时间新→旧排序。

### 3. JSON 严格校验
- 只允许 `nameKeywords/extensions/modifiedAfter/modifiedBefore/pathContains/directoriesOnly/unsupportedReason` 字段。
- 重复字段、未知字段、错误类型直接拒绝；日期必须是带时区的 ISO 8601（`Z` 或 `±HH:mm`）且年份 1900–2200；`JsonDocument` 最大深度收紧到 16（默认 64）。
- 仍保留从文字中截取第一个 `{` 到最后一个 `}` 的容错；模型只能生成筛选条件，实际文件结果仍由本地 USN 索引产生。

### 4. 筛选条件可编辑
- AI 找文件窗口解析完成后把条件回填到可展开的「调整筛选条件」：
  - 文件名关键词（空格/逗号分隔，最多 12 个）
  - 类型（`.pdf, .docx`；自动补点、归一化大小写）
  - 修改时间起（本地，含）/ 止（本地，不含）
  - 路径包含
  - 仅文件夹
- 点击「按这些条件搜索」直接本地重搜，状态标注「手动调整筛选条件」；非法时间、时间倒序、仅文件夹与类型冲突、空条件会明确提示。

### 5. 文档
- `README` 和 `docs/AI阶段一验收说明.md` 补充：DPAPI 只保护静态存储；请求时解密后的 Key 在当前进程内存中使用，不写日志/设置/备份。

## 二、AI 0.6 单文档助手

### 入口与流程
- 文档预览窗口标题栏新增「AI 解读」（仅 `DocumentTextExtractor` 支持的非图片文档且 AI 开启时显示）。
- 用户主动打开单份文档并点击后，本机 `DocumentTextExtractor.Extract` 提取文本；用户选择「总结全文 / 提取关键要点 / 自由提问」，再点击「发送给 DeepSeek」才会请求。
- 可展开「查看将发送的文档文本」预览；窗口显示格式、抽取字数、是否截断。预览窗口和 AI 文档窗口不会被主面板 Topmost 遮挡（打开前收起主面板）。

### 支持格式与边界
- `.txt/.md/.markdown/.log/.csv`、`.docx`、`.xlsx`、`.pptx`、`.pdf`（文本模式）。
- 图片（PNG/JPG 等）不显示 AI 入口；旧版 `.doc/.xls/.ppt` 等不支持文本抽取。
- 单次最多发送文档前 **20,000 字**；超出时文件信息与结果前均提示已截断，后续内容未发送。自由提问最多 2,000 字并显式提示。
- 只发送文件名与文档文本，不发送完整本地路径；不读其他文件、不扫描全盘、不做全盘内容索引、不自动上传，不执行文件操作。
- PDF 抽取是现有 Flate/Tj/TJ 文本模式，扫描版 PDF/复杂字体可能提取不可靠（窗口会显示提取结果/失败信息）；不做 OCR 文档识别。

### 结果
- 结果以 Markdown 渲染展示；支持取消请求、复制 Markdown；错误/超时/取消显示可读状态。
- 单文档、单轮；对话历史/多轮会话仍后置。

## 三、验证

- `dotnet build QuickPalette.sln`：0 错误。
- 全测试：**564 全绿**（170 Domain + 297 Infrastructure + 46 Screenshot + 51 AI）。
- 新增 12 项：文件查询评测 1（内含 30 条用例）、JSON 严格校验 4、HttpClient 注入复用 1、文档提示词 6。
- 截图验收钩子：
  - `--ai-filefind-shot`：展开「调整筛选条件」，展示 2 条合成命中；
  - `--ai-document-shot`：用临时 Markdown 文件验证提取（69 字）与 AI 文档窗口 Markdown 渲染；
  - `--preview-ai-button-shot`：预览窗口标题栏显示「AI 解读」按钮。
- 真实 DeepSeek 验证：`--ai-filefind-model-shot` 用「关于数据库设计的文档」跑通严格 JSON 解析（状态：DeepSeek 解析）；`--ai-document-model-shot` 用临时 Markdown 文档真实发送「总结全文」，状态为「已完成」并返回 Markdown 摘要/要点（截图 `%TEMP%\qp_ai_document_model_shot.png`）。DeepSeek 的协议/超时/取消/错误映射已有测试。

## 四、补充：AI 找文件结果单击预览（2.13.0.564）

- `AiFileSearchWindow` 结果行单击时调用与主界面相同的 `PreviewWindow`（窗口放在 AI 找文件窗口旁）；支持 `DocumentTextExtractor` 可预览的文档或系统注册了预览处理器的文件，目录和不可预览类型会收起旧预览。
- 双击仍打开文件，右键菜单仍保留；窗口关闭或失焦到其他应用时收起预览；点击回 AI 找文件窗口时保留预览。文件搜索窗口/预览窗口都带 Topmost/失焦保护，行为与主面板预览一致。
- 验证钩子 `--ai-filefind-preview-shot`：用真实临时 Markdown 文件构造结果，调用与单击相同的 `ShowPreviewForHit`，实际生成预览窗口并提取显示正文；截图 `%TEMP%\qp_ai_filefind_preview_window_shot.png` 与 `%TEMP%\qp_ai_filefind_preview_shot.png`。本次未新增自动化测试，总数仍为 564。

## 五、修复：自然语言多关键词过严（2.14.0.565）

- **问题**：用户输入「帮我找一下我那个计算机设计大赛人工智能的那个证书PDF」，模型把记忆不准的“证书”也当必含文件名关键词，导致目标文件（`中国大学生计算机设计大赛人工智能.pdf`）被排除；只保留“人工智能”才搜到。
- **根因**：`SearchMetadata` 对多个 `NameKeywords` 采取 AND 语义；自然语言里的描述性词/泛称并不保证在文件名里。
- **修复**：
  - `FileMetadataQuery.MatchAllNameKeywords`（默认 true 兼容旧调用）；模型/本地自然语言解析结果设为 false。
  - 模糊模式：关键词数为 N 时至少命中 N-1 个（N≥2；N=1 仍精确/前缀/子串）；得分 = 400 + 100×命中数，命中越多越靠前；严格模式仍要求全中。
  - DeepSeek 提示词：最多 4 个、优先 1–3 个关键词；不要求全部出现；不要把“证书/文档/报告/文件/照片/截图/资料”等泛称当关键词。
  - 「调整筛选条件」加「所有关键词都必须匹配」复选框（默认不勾）；摘要会显示“至少命中 N 个，命中越多越靠前”或“且”。
  - 新增回归测试 `FuzzyModelKeywords_AllowOneMissingHint_AndRankMoreMatchesFirst`。
- **真实复测**：`--ai-filefind-fuzzy-shot` 用用户原查询、真实 DeepSeek + 真实本地索引；模型返回「计算机设计大赛 / 人工智能」，本地找到 9 条，目标文件排第 1 位。截图 `%TEMP%\qp_ai_filefind_fuzzy_shot.png`。测试总数 565（171 Domain + 297 Infrastructure + 46 Screenshot + 51 AI）。

## 六、修复：AI 找文件里 xlsx 预览闪一下消失（2.14.1.565）

- **现象**：自然语言找文件结果中单击表格（xlsx）时预览窗口闪一下就被隐藏；其他文档正常。
- **定位**：日志显示 xlsx 经系统处理器 `PreviewHost.exe` 加载后，前台根窗口变成 WPS 表格 `et.exe` 的 `XLMAIN` 窗口。`AiFileSearchWindow` 的旧失焦逻辑只认本窗口/PreviewWindow 句柄，误判为切到外部应用并立即 `HidePreview()`。
- **修复**：`CheckPreviewForeground` 通过周期性（300ms）检查前台根窗口所属进程，本进程 / PreviewWindow / PreviewHost / Office-WPS 预览宿主（et、wps、wpp、winword、excel、powerpnt、prevhost）视为预览上下文；其他应用（Chrome、资源管理器等）才收起预览。WPF `Deactivated` 事件仍即时触发检查，定时器负责“文件窗已失焦后前台再直接切到别的应用”的兜底。
- **验证**：真实 `.xlsx` + 真实系统预览处理器，6 秒后 `previewVisible=true`；Markdown 预览回归正常。诊断钩子：`--ai-filefind-handler-preview-shot`（设置 `QP_AI_PREVIEW_TEST_FILE`）。无新增自动化测试，565 全绿；构建 0 错误。
