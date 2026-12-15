# 轻启 · 内容语义检索可行性 POC

这是 AI 阶段 5 的**独立可行性验证**，不是正式产品功能：

- 不接入主程序 UI、托盘、热键、USN 文件索引或安装包；
- 只在用户显式运行命令时读取指定文件夹；
- 索引是独立文件，删掉即完全撤销；
- 不访问网络；默认模型来自 NuGet 资产，推理在本机 ONNX Runtime 上完成。

## 为什么没有直接进主界面

阶段 5 原计划的停止规则是：如果无法稳定复现，或改善只是偶尔有效，就停在阶段 4，不把半成品塞进主界面。本次 POC 的默认 ONNX 模型是 `all-MiniLM-L6-v2`（英语为主）；实测英文语料可用，但**中文语义检索质量很差**（见下方结果），因此本轮没有产品化，也没有修改产品版本/安装包。

## 范围

- 仅文本类文件：`.txt .md .markdown .cs .ts .tsx .js .jsx .json .xml .xaml .yml .yaml .ps1 .py .java .go .rs .c .h .cpp .hpp .sql .html .htm .css .log .ini .conf .toml .sh .bat .cmd`，
  可用 `--ext` 缩小范围。
- 跳过 `.git .vs .idea bin obj node_modules dist packages target .venv` 等目录；跳过符号链接。
- 默认单文件上限 512 KiB；超过上限或疑似二进制的文件跳过。
- 分块默认 700 字符、重叠 100 字符；`OnnxVectorEncoder` 默认 256 token 上限。
- 不做 PDF/Office 正文抽取、OCR、图片/视频/音频语义、录屏理解或云端上传；不做后台监听/自动更新索引。

## 依赖与模型

- `SurrealForge.Vector.Onnx.MiniLM` 1.3.0（MIT）提供本地 ONNX 编码器与 `all-MiniLM-L6-v2` 模型资产（384 维，归一化向量）。
- 首次 `dotnet restore/build` 需要从 NuGet 获取依赖和模型；运行时不联网。
- 也支持显式传入其他 WordPiece BERT 风格的 ONNX 模型：
  `--model <model.onnx> --vocab <vocab.txt>`。索引头保存模型指纹，换模型后必须重建索引。

## 用法

在仓库根目录执行（`dotnet run` 首次会还原 NuGet 包）：

```powershell
# 建立独立索引（示例：自己的 Markdown/TXT 文件）
dotnet run --project tools/QuickPalette.SemanticPoc -- index D:\Notes --ext .md,.txt --limit 5000

# 检索
dotnet run --project tools/QuickPalette.SemanticPoc -- search "how to rotate backup archives" --top 5

# 可重复的合成语料基准（生成临时文件，默认跑完删除）
dotnet run --project tools/QuickPalette.SemanticPoc -- benchmark --files 2000 --lang en --top 5
dotnet run --project tools/QuickPalette.SemanticPoc -- benchmark --files 2000 --lang zh --top 5

# 保留临时语料/索引以便检查
dotnet run --project tools/QuickPalette.SemanticPoc -- benchmark --files 200 --lang en --keep
```

常用选项：

| 选项 | 默认 | 说明 |
|---|---|---|
| `--index <文件>` | `%LOCALAPPDATA%\QuickPalette\SemanticPoc\index.bin` | 独立索引文件 |
| `--limit <N>` | 5000 | 单次建立索引最多文件数；0 = 不限制 |
| `--max-file-kb <N>` | 512 | 单文件大小上限 |
| `--chunk-chars <N>` | 700 | 内容分块字符数 |
| `--overlap <N>` | 100 | 分块重叠字符数 |
| `--top <N>` | 5 | 返回结果数（1–50） |
| `--threads <N>` | 2 | ONNX Runtime intra-op 线程数 |
| `--batch <N>` | 16 | 嵌入批大小 |
| `--max-seq <N>` | 256 | token 序列上限 |
| `--model <路径>` / `--vocab <路径>` | 内置 MiniLM | 替换为自定义 ONNX/vocab |

索引格式是独立二进制文件（`QPS1` 魔数、格式版本、根路径、模型指纹、维度、块数、逐块相对路径/起始行/文本/向量），不写 Windows USN 索引，也不写设置文件。混合中文语料可以索引，但默认英文模型对中文查询的语义质量不可用。

## 可行性验证

环境：本机 Windows，.NET 9，`SurrealForge.Vector.Onnx.MiniLM` 1.3.0，CPU ONNX，线程 2，batch 16。指标为一次本机运行结果，非用户样本的准确率承诺。

### 合成语料（每主题多份小文本，改写查询，topK=5）

| 语料 | 文件/块 | 主题/查询 | Hit@1 | Hit@5 | MRR | 建索引 | 查询均值/p95 | 索引 | 工作集峰值 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 英文 | 2000 / 2000 | 20 / 40 | 95.0% | 95.0% | 0.9500 | 30.61 s | 5.8 / 7.2 ms | 3.59 MiB | 237 MiB |
| 中文 | 2000 / 2000 | 10 / 20 | **30.0%** | **30.0%** | **0.3000** | 58.49 s | 7.8 / 9.2 ms | 3.76 MiB | 319 MiB |

英文 embedding 吞吐约 66 chunks/s；中文约 34.5 chunks/s（中文被英语词表拆碎/削弱）。

### 真实仓库样本（`src\QuickPalette.App`，仅本机观察）

- 105 个文本/code 文件、2167 块、1.42 MB 文本；扫描 0.06 s，嵌入 105.88 s（约 20.5 chunks/s），索引 4.74 MiB。
- 查询 `Markdown renderer FlowDocument for AI reply` → top1 为 `Services\MarkdownRenderer.cs:1`；
  `send DeepSeek chat request with timeout and error handling` → top1 为 `Services\AiChatService.cs`。
- 中文查询 `剪贴板历史窗口的搜索` → top1 是 OCR 字库字典文件；**不可用**。

## 结论/停止规则

**不产品化，停在阶段 4 交付。**

1. 中文场景质量不可接受（合成基线 Hit@1 30%），而轻启用户主要使用中文；不能把这种结果当语义搜索上线。
2. 当前 SDK/可用 NuGet 资产里只有英语 MiniLM 的已验证本地模型；没有完成中文/多语言 Embedding 模型的质量与许可验证。
3. 真实源码样本索引 2167 块耗时约 106 秒；即使后台运行，还需要实测增量更新、缓存、模型分发体积（模型约 86 MiB）与内存策略，才能谈产品化。
4. POC 已保留为可复现实验；主程序、USN 搜索、安装包和 2.11.0.552 版本不变。后续若继续，应先单独验证中文/多语言 ONNX Embedding 模型，再评估是否值得做独立内容索引。
