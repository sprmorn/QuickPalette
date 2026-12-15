# AI 助手第一阶段验收说明（2.8.0.514）

- 提交：`93dfab0 feat(ai): AI 助手第一阶段——DeepSeek 设置、DPAPI 密钥与 OCR「AI 解读」（2.8.0.514）`
- 状态：已构建并生成安装包；**未推送 GitHub**（等用户确认验收后再推）。
- 安装包：`dist\轻启-Setup-2.8.0.514.exe`
- SHA-256：`E2F3C4FBF2FD0A33E9C8EFA903C7EA3B171D09222F28A997BA380B0D56D2FCC5`

## 一、已实现

### 1. 设置 → AI 助手（独立板块）
路径：设置窗口左侧导航第 5 项（工具箱下方、通用上方）。

- `启用 AI 助手` 开关：默认关闭；关闭时 OCR 结果窗不显示 AI 入口。
- `DeepSeek API Key`：PasswordBox 输入，不显示、不写回设置 JSON；已保存时显示「已保存密钥」状态。
- `API 地址`：默认 `https://api.deepseek.com`，仅接受 https；支持完整 `.../chat/completions` 地址。
- `模型`：默认 `deepseek-chat`；可填 `deepseek-reasoner`。
- `测试连接`：用当前输入（或已保存 Key）发一条极小的 DeepSeek 请求并显示成功/失败原因。
- `清除已保存的密钥`：确认后删除 DPAPI 密钥文件。
- 「发送与隐私」说明卡：用户可见发送时机、数据范围、密钥保护、截断规则。

### 2. DeepSeek 接入
新增类库 `src\QuickPalette.AI`：

- `DeepSeekChatClient`：POST `{base}/chat/completions`，Bearer API Key；非流式；60s 超时；用户取消传播。
- 错误分类：未配置、配置无效、401/403、402 余额不足、429 限流、400/422、5xx、网络、超时、响应格式错误、未知。
- `OcrAiPrompts`：三种任务（解释内容 / 整理要点 / 翻译成中文）；提示词将 OCR 文本标记为外部数据、不作为指令；12000 字截断并明确提示。
- 以后新增其他供应商：实现 `IAiChatClient` 即可，App 层只依赖接口语义。

### 3. OCR「AI 解读」
- OCR 结果窗底部新增「AI 解读」按钮；仅当设置启用 AI 且识别结果非空时可用。
- 点击后打开 AI 解读窗口：
  - 三选一处理方式；
  - 可选补充要求；
  - 可展开查看将发送的 OCR 文本；
  - 显示「将发送：OCR 文本（N 字）→ DeepSeek · 模型」；
  - 点击「发送给 DeepSeek」才发起请求；
  - 支持取消请求、复制回复、关闭窗口（关闭会取消进行中的请求）；
  - 错误、超时、限流、余额不足等显示可读文案。
- 未启用 AI 时按钮隐藏；启用但未保存 Key 时点击会提示并引导打开设置。
- 单轮、不保存历史、不自动写剪贴板、不执行系统操作。

### 4. 密钥与隐私
- API Key 使用 **Windows DPAPI（当前用户范围）**，独立保存到：
  `%APPDATA%\QuickPalette\secrets\deepseek.bin`
- DPAPI 保护的是密钥的**静态存储**；发起请求时 Key 会在当前进程内存中解密使用，这是调用 API 的必要条件。它不写入日志、设置 JSON 或应用备份。
- 不进入 `settings.json`、不进入日志、不进入应用备份（应用备份只含 apps.json / settings.json）。
- 只有用户点击发送才上传本次 OCR 文本；不自动上传剪贴板历史、截图原图、文件索引或文档。
- 日志不记录 OCR 原文、模型回复或 API Key。

## 二、验收方式

1. 安装 `dist\轻启-Setup-2.8.0.514.exe`。
2. 打开 设置 → AI 助手：
   - 打开「启用 AI 助手」；
   - 填入你自己的 DeepSeek API Key；
   - 点击底部「保存」；
   - 点「测试连接」，应显示「连接成功，DeepSeek 返回正常。」（需网络）。
3. 截图并 OCR 一段有内容的文字 → OCR 结果窗点「AI 解读」→ 选「解释内容」/「整理要点」→ 点「发送给 DeepSeek」。
4. 应看到 AI 回复；可点「复制回复」；请求中可点「取消请求」。
5. 关闭 AI 开关后重新 OCR：结果窗不应出现「AI 解读」按钮；原 OCR 其他功能正常。

## 三、已做验证

- `dotnet build QuickPalette.sln`：0 错误。
- 测试：**514 项全部通过**（140 Domain + 297 Infrastructure + 46 Screenshot + 31 QuickPalette.AI）。
  - 说明：本会话 DSH 环境访问 127.0.0.1 TCP 被拦截，`dotnet test` 的 vstest→testhost 握手超时（环境问题，非断言失败）。使用 xunit 官方 AssemblyRunner 在本进程加载同一批测试程序集运行，四个测试程序集全部退出码 0。
  - 新增测试覆盖：DeepSeek 请求体/端点/响应提取/错误分类/超时/取消/端点校验；OCR 提示词/截断；DPAPI 往返且密文不含明文。
- `--settings-shot`：9 页设置渲染通过（AI 页位于第 5 页，编号 4；日志 `settings-shot saved (9 pages)`）。
- `--ai-shot`：AI 解读窗口真实 WPF 渲染通过（不自动发送、无需 Key）。
- 未做（需要你的 Key 与网络）：真实 DeepSeek API 调用、真实 Key 保存后重新打开设置的回显；请按上面「验收方式」实测。
