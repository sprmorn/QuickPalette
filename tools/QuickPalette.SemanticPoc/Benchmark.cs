namespace QuickPalette.SemanticPoc;

using System.Diagnostics;
using System.Text;

public sealed record BenchmarkOptions
{
    public int Files { get; init; } = 2000;
    public int TopK { get; init; } = 5;
    public string Language { get; init; } = "en";
    public bool Keep { get; init; }
    public string? WorkDirectory { get; init; }
}

/// <summary>
/// 可重复的合成语料可行性验证：生成小文本文件 → 独立索引 → 用改写后的查询检索 →
/// 输出 Hit@1/Hit@K、MRR、索引时间、查询延迟、索引大小和内存。语料不落库、可整体删除。
/// 这是 POC 评测，不是产品搜索 UI。
/// </summary>
public static class Benchmark
{
    private sealed record Topic(string Name, string[] Facts, string[] Queries);

    private static readonly string[] NoiseSentences =
    {
        "This note belongs to the internal engineering knowledge base.",
        "Review the checklist with the team before the next release.",
        "The document id is only an identifier and has no semantic meaning.",
        "Keep the runbook short and update it when the process changes.",
        "The appendix lists owners and links to related material.",
        "Example values are fictional and do not describe a production account.",
        "Search the handbook for the full procedure before continuing.",
    };

    private static readonly Topic[] EnglishTopics =
    {
        new("database-connection-pool",
            new[]
            {
                "The application reuses a fixed set of open database connections to avoid the cost of creating a new socket for every request.",
                "When all pooled connections are busy, incoming queries wait in a queue until a connection is returned or the timeout expires.",
                "A leak in pooled connections eventually causes request timeouts and the error connection pool exhausted."
            },
            new[]
            {
                "why do requests time out waiting for a free database connection",
                "reusing open connections instead of opening a new socket for every query"
            }),
        new("authentication-session",
            new[]
            {
                "After a successful login the server issues a signed token that expires after a short period.",
                "Expired access tokens can be renewed with a refresh token stored in an encrypted cookie.",
                "If the signing key is rotated, tokens issued with the previous key become invalid."
            },
            new[]
            {
                "the session stops working after a short while",
                "renewing login credentials with a refresh token"
            }),
        new("responsive-layout",
            new[]
            {
                "Flexbox distributes available space among items along a single axis.",
                "Grid defines rows and columns and lets content occupy explicit named areas.",
                "Using minmax and auto-fit keeps cards responsive when the viewport changes."
            },
            new[]
            {
                "responsive card layout that adapts to the screen width",
                "arranging interface elements in rows and columns"
            }),
        new("image-export",
            new[]
            {
                "The exporter resizes a bitmap with bicubic interpolation and writes it to a PNG file.",
                "Alpha transparency is preserved only when the output format supports an alpha channel.",
                "Compression quality has no effect on lossless PNG output."
            },
            new[]
            {
                "keeping the transparent background when saving a picture",
                "shrinking a photograph and writing it to disk"
            }),
        new("refund-policy",
            new[]
            {
                "The customer must return the item within thirty days to receive a full refund.",
                "Refunds are sent to the original payment method after the returned goods are inspected.",
                "Shipping fees are refunded only when the return was caused by a seller error."
            },
            new[]
            {
                "getting money back after returning a purchase",
                "how long do I have to send an item back for a full refund"
            }),
        new("windows-service",
            new[]
            {
                "The worker registers itself as a Windows service and starts automatically at boot.",
                "Event log entries explain why the service stopped unexpectedly.",
                "The recovery tab can restart the process after a crash."
            },
            new[]
            {
                "make a background program start automatically with Windows",
                "check the event log for a crashed daemon"
            }),
        new("backup-rotation",
            new[]
            {
                "Every night the database is copied to a compressed archive on a separate disk.",
                "Old snapshots are deleted after ten days to limit disk usage.",
                "An incremental backup records only pages that changed since the previous run."
            },
            new[]
            {
                "keeping daily copies of data and deleting old ones",
                "saving only changed blocks since yesterday instead of a full copy"
            }),
        new("password-hashing",
            new[]
            {
                "Password hashes are salted with a random value to defeat rainbow tables.",
                "Use bcrypt or Argon2 with a high work factor so verification is deliberately slow.",
                "Never encrypt passwords with a reversible cipher."
            },
            new[]
            {
                "storing user passwords safely so they cannot be reversed",
                "slowing down brute force attacks on credentials"
            }),
        new("queue-retry",
            new[]
            {
                "A consumer acknowledges a message only after the handler succeeds.",
                "Failed deliveries are retried with exponential backoff up to five attempts.",
                "After the retry limit the message is moved to a dead letter queue."
            },
            new[]
            {
                "what happens when a queue message fails repeatedly",
                "waiting longer between delivery attempts"
            }),
        new("container-image",
            new[]
            {
                "A multi-stage Dockerfile builds code in one image and copies only the binary into a smaller runtime image.",
                "Each RUN instruction creates a cached layer that is reused when its inputs do not change.",
                "The dockerignore file keeps test data and node_modules out of the build context."
            },
            new[]
            {
                "reducing the size of a container image",
                "speeding up repeated builds using cached layers"
            }),
        new("unit-test-doubles",
            new[]
            {
                "A stub returns a fixed value so the test does not call the real HTTP service.",
                "A mock verifies that a method was called with the expected arguments.",
                "Tests become fragile when they assert private implementation details."
            },
            new[]
            {
                "replacing an external service in a test with a fake response",
                "checking that a function was invoked during a test"
            }),
        new("keyboard-shortcuts",
            new[]
            {
                "A low-level keyboard hook intercepts key presses before they reach the focused window.",
                "The hotkey manager registers Alt+Space globally with the RegisterHotKey API.",
                "Modifier keys must be released so other applications do not see stuck keys."
            },
            new[]
            {
                "capturing a key combination even when another window has focus",
                "stuck control and shift keys after a shortcut"
            }),
        new("csv-export",
            new[]
            {
                "Fields containing commas are quoted and inner quotes are doubled.",
                "The output starts with a UTF-8 byte order mark so Excel recognises Chinese characters.",
                "Each record is terminated with CRLF on Windows."
            },
            new[]
            {
                "writing spreadsheet data with commas inside text values",
                "Chinese characters appear garbled in Excel"
            }),
        new("dns-lookup",
            new[]
            {
                "The resolver first checks the local cache before contacting a DNS server.",
                "A CNAME record points one hostname to another canonical name.",
                "TTL tells the cache how long an answer may be reused."
            },
            new[]
            {
                "finding the IP address for a domain name",
                "how long can a name lookup result be cached"
            }),
        new("document-template",
            new[]
            {
                "A document template contains placeholders that are replaced when the report is generated.",
                "The library converts the final file to PDF for distribution.",
                "Track changes must be accepted before the protected document is published."
            },
            new[]
            {
                "generating a report from a template with fields",
                "exporting a finished word processor file for printing"
            }),
        new("git-conflict",
            new[]
            {
                "A conflict appears when both branches change the same lines of a file.",
                "The merge marker shows the current branch version and the incoming version.",
                "After editing, stage the resolved file and continue the merge."
            },
            new[]
            {
                "two branches edited the same code and Git stopped",
                "how to finish after resolving overlapping edits"
            }),
        new("logging",
            new[]
            {
                "Debug messages are useful during development but are suppressed in production.",
                "A warning indicates a recoverable problem while an error indicates a failed operation.",
                "Structured logs store fields such as request id and elapsed time."
            },
            new[]
            {
                "choosing how much diagnostic detail to write to disk",
                "recording failure details together with request identifiers"
            }),
        new("thread-synchronization",
            new[]
            {
                "A mutex ensures that only one thread enters the critical section at a time.",
                "A semaphore limits how many workers can access a resource concurrently.",
                "Waiting inside a lock for another thread can deadlock the process."
            },
            new[]
            {
                "prevent two threads from modifying the same data simultaneously",
                "limit the number of parallel workers"
            }),
        new("http-caching",
            new[]
            {
                "A response with Cache-Control max-age may be stored by the browser for that many seconds.",
                "The ETag lets the client send If-None-Match and receive 304 Not Modified when nothing changed.",
                "A proxy cache respects the Vary header when storing versions for different languages."
            },
            new[]
            {
                "the browser reuses a downloaded file without asking again",
                "the server tells the client that content is unchanged"
            }),
        new("audio-cleanup",
            new[]
            {
                "A band-pass filter removes low rumble and high hiss from a voice recording.",
                "Applying a noise gate mutes background sound between spoken phrases.",
                "Normalisation raises the volume of quiet passages to a target level."
            },
            new[]
            {
                "cleaning up background hiss in a speech clip",
                "quiet parts become louder after processing audio"
            }),
    };

    private static readonly Topic[] ChineseTopics =
    {
        new("数据库连接池",
            new[]
            {
                "程序复用一组已经打开的数据库连接，避免每个请求都重新建立网络套接字。",
                "当连接池里的连接全部被占用时，新的查询只能排队等待可用的连接，超过超时时间就会失败。",
                "如果连接没有及时归还，连接池耗尽之后请求就会大量超时。"
            },
            new[] { "为什么请求会排队等待数据库连接然后超时", "复用已经打开的数据库连接而不重新建立连接" }),
        new("密码安全",
            new[]
            {
                "密码哈希会加入随机盐值，防止攻击者用彩虹表批量还原弱密码。",
                "使用 bcrypt 或 Argon2 并设置足够高的工作因子，让密码验证故意变慢。",
                "不要用可以解密的对称加密保存用户的登录密码。"
            },
            new[] { "怎样安全地保存用户密码让密码无法被还原", "如何增加破解登录凭据的成本" }),
        new("退款政策",
            new[]
            {
                "顾客需要在购买后三十天内退回商品，才能获得全额退款。",
                "退回的商品经过检查之后，退款会原路返回到原来的付款方式。",
                "只有当退货原因是卖家发错或商品有问题时，运费才会一起退还。"
            },
            new[] { "退货之后怎样拿回买衣服的钱", "购买后多久之内可以把商品寄回来申请退款" }),
        new("备份轮换",
            new[]
            {
                "每天夜里数据库会被复制成压缩归档文件，保存到另一块独立的硬盘上。",
                "超过十天的旧快照会被自动删除，避免占满磁盘空间。",
                "增量备份只保存从上次备份以来发生变化的页面。"
            },
            new[] { "每天保存数据副本并且清理过期备份", "只备份昨天之后有改动的数据块" }),
        new("响应式布局",
            new[]
            {
                "弹性盒布局会沿着一个轴把可用空间分配给子元素。",
                "网格布局可以同时定义行和列，让内容占据明确的区域。",
                "使用 minmax 和 auto-fit 能让卡片随着浏览器窗口宽度自动调整。"
            },
            new[] { "卡片如何随着手机屏幕宽度自动适配", "用行列把网页里的元素排整齐" }),
        new("消息队列重试",
            new[]
            {
                "消费者只有在处理成功之后才确认消息已经收到。",
                "投递失败的消息会按照指数退避重试，最多尝试五次。",
                "超过重试次数之后，消息会被转移到死信队列。"
            },
            new[] { "队列消息反复处理失败之后会被放到哪里", "每次失败之后等待更长时间再重试投递" }),
        new("图片导出",
            new[]
            {
                "导出器会使用双三次插值缩放位图，然后把它保存成 PNG 文件。",
                "只有当目标格式支持透明通道时，图片的透明背景才会被保留下来。",
                "压缩质量参数不会影响无损 PNG 的输出结果。"
            },
            new[] { "保存图片时怎样保留透明背景", "把照片缩小尺寸后写入磁盘" }),
        new("日志级别",
            new[]
            {
                "调试级别的日志在开发时很有用，但在生产环境会被关闭。",
                "警告表示可以恢复的问题，错误表示某个操作已经失败。",
                "结构化日志会保存请求编号和耗时这些字段。"
            },
            new[] { "怎样选择写入磁盘的诊断信息详细程度", "记录失败详情和请求编号" }),
        new("注册全局热键",
            new[]
            {
                "底层键盘钩子可以在按键到达当前焦点窗口之前拦截它们。",
                "热键管理器使用 RegisterHotKey 接口注册全局的 Alt 加空格组合键。",
                "修饰键必须被正确释放，否则其他程序会看到一直按住的按键。"
            },
            new[] { "另一个窗口有焦点时也能响应键盘组合键", "按下快捷键之后控制键和换挡键像卡住了一样" }),
        new("DNS 缓存",
            new[]
            {
                "解析器会先检查本机缓存，然后再联系 DNS 服务器。",
                "CNAME 记录会把一个主机名指向另一个规范名称。",
                "TTL 决定了一条解析结果可以被缓存多长时间。"
            },
            new[] { "根据域名找到对应的 IP 地址", "域名查询的结果可以缓存多久" }),
    };

    public static async Task<int> RunAsync(LocalEmbedder embedder, BenchmarkOptions options, CancellationToken ct = default)
    {
        var languages = options.Language.Equals("both", StringComparison.OrdinalIgnoreCase)
            ? new[] { "en", "zh" }
            : options.Language.Equals("zh", StringComparison.OrdinalIgnoreCase)
                ? new[] { "zh" }
                : new[] { "en" };
        foreach (var language in languages)
        {
            await RunOneAsync(embedder, language, options, ct);
        }
        return 0;
    }

    private static async Task RunOneAsync(LocalEmbedder embedder, string language, BenchmarkOptions options, CancellationToken ct)
    {
        var topics = language == "zh" ? ChineseTopics : EnglishTopics;
        var files = Math.Max(1, options.Files);
        var topK = Math.Clamp(options.TopK, 1, 20);
        var workRoot = Path.Combine(
            string.IsNullOrWhiteSpace(options.WorkDirectory)
                ? Path.GetTempPath()
                : Path.GetFullPath(options.WorkDirectory),
            "qp-semantic-poc-bench-" + language + "-" + Guid.NewGuid().ToString("N")[..8]);
        var docsDir = Path.Combine(workRoot, "docs");
        Directory.CreateDirectory(docsDir);

        Console.WriteLine();
        Console.WriteLine($"=== Semantic POC benchmark ({language}) ===");
        Console.WriteLine($"model: {Path.GetFileName(embedder.ModelPath)} · dimension {embedder.Dimension} · local ONNX · CPU");
        Console.WriteLine($"generating {files} small text files across {topics.Length} themes in {workRoot}");

        var topicByDocument = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < files; i++)
        {
            var ti = i % topics.Length;
            var topic = topics[ti];
            var sb = new StringBuilder();
            var shift = (i / topics.Length) % topic.Facts.Length;
            sb.AppendLine(topic.Facts[shift]);
            sb.AppendLine(topic.Facts[(shift + 1) % topic.Facts.Length]);
            sb.AppendLine(topic.Facts[(shift + 2) % topic.Facts.Length]);
            sb.AppendLine(NoiseSentences[(i * 5 + ti) % NoiseSentences.Length]);
            if (language == "zh") sb.AppendLine("这是一份内部知识库笔记，仅用于本地语义检索可行性验证。");
            sb.AppendLine($"Document identifier: doc-{i:D5}.");
            var relative = $"doc-{i:D5}.txt";
            await File.WriteAllTextAsync(Path.Combine(docsDir, relative), sb.ToString(), new UTF8Encoding(false), ct);
            topicByDocument[relative] = ti;
        }

        var build = await TextCorpus.BuildIndexAsync(embedder, docsDir, new IndexBuildOptions
        {
            Limit = files,
            ChunkChars = 700,
            OverlapChars = 80
        }, ct);
        var index = build.Index;
        var stats = build.Stats;
        var indexPath = Path.Combine(workRoot, "index.bin");
        SemanticIndexStore.Save(index, indexPath);
        var indexBytes = new FileInfo(indexPath).Length;

        var queries = new List<(string Text, int Topic)>();
        for (var ti = 0; ti < topics.Length; ti++)
        {
            foreach (var q in topics[ti].Queries) queries.Add((q, ti));
        }

        var queryTimes = new List<double>();
        var hitsAt1 = 0;
        var hitsAtK = 0;
        var reciprocalRankSum = 0.0;
        var misses = new List<string>();
        foreach (var (queryText, expectedTopic) in queries)
        {
            ct.ThrowIfCancellationRequested();
            var sw = Stopwatch.StartNew();
            var queryVector = await embedder.EmbedAsync(queryText, ct);
            var ranked = index.Chunks
                .Select((chunk, index) => (Chunk: chunk, Score: Dot(queryVector, chunk.Vector), Index: index))
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Index)
                .Take(topK)
                .ToList();
            sw.Stop();
            queryTimes.Add(sw.Elapsed.TotalMilliseconds);

            var firstRelevantRank = 0;
            for (var rank = 0; rank < ranked.Count; rank++)
            {
                var relative = ranked[rank].Chunk.RelativePath;
                if (topicByDocument.TryGetValue(relative, out var actual) && actual == expectedTopic)
                {
                    firstRelevantRank = rank + 1;
                    break;
                }
            }
            if (firstRelevantRank == 1) hitsAt1++;
            if (firstRelevantRank > 0)
            {
                hitsAtK++;
                reciprocalRankSum += 1.0 / firstRelevantRank;
            }
            else if (misses.Count < 4)
            {
                var top = ranked.Count == 0 ? "(no results)" : ranked[0].Chunk.RelativePath;
                misses.Add($"{queryText} → top1 {top} (wanted theme {topics[expectedTopic].Name})");
            }
        }

        var process = Process.GetCurrentProcess();
        var queryCount = queries.Count;
        var totalQueryMs = queryTimes.Sum();
        var sorted = queryTimes.OrderBy(x => x).ToList();
        var p95 = sorted[Math.Min(sorted.Count - 1, (int)Math.Ceiling(sorted.Count * 0.95) - 1)];
        Console.WriteLine($"files: discovered={stats.FilesDiscovered} indexed={stats.FilesIndexed} skipped={stats.FilesSkipped} chunks={stats.Chunks} chars={stats.Characters}");
        Console.WriteLine($"index build: scan={stats.ScanElapsed.TotalSeconds:F2}s embed={stats.EmbedElapsed.TotalSeconds:F2}s total={stats.ScanElapsed.TotalSeconds + stats.EmbedElapsed.TotalSeconds:F2}s");
        if (stats.EmbedElapsed.TotalSeconds > 0)
            Console.WriteLine($"throughput: {stats.Chunks / stats.EmbedElapsed.TotalSeconds:F1} chunks/s ({stats.FilesIndexed / stats.EmbedElapsed.TotalSeconds:F1} files/s, embedding phase only)");
        Console.WriteLine($"retrieval: queries={queryCount} topK={topK}");
        Console.WriteLine($"Hit@1={hitsAt1 / (double)queryCount:P1} Hit@{topK}={hitsAtK / (double)queryCount:P1} MRR={reciprocalRankSum / queryCount:F4}");
        Console.WriteLine($"query latency: avg={totalQueryMs / queryCount:F1}ms p95={p95:F1}ms (query embed + cosine over {index.Chunks.Count} chunks)");
        Console.WriteLine($"index size: {indexBytes / 1024.0 / 1024.0:F2} MiB ({indexBytes / Math.Max(1, index.Chunks.Count) / 1024.0:F2} KiB/chunk)");
        Console.WriteLine($"memory: workingSet={process.WorkingSet64 / 1024.0 / 1024.0:F0} MiB peakWorkingSet={process.PeakWorkingSet64 / 1024.0 / 1024.0:F0} MiB managedHeap={GC.GetTotalMemory(false) / 1024.0 / 1024.0:F1} MiB");
        Console.WriteLine($"index file: {indexPath}");
        if (misses.Count > 0)
        {
            Console.WriteLine("sample misses:");
            foreach (var miss in misses) Console.WriteLine("  " + miss);
        }
        else
        {
            Console.WriteLine("sample misses: none");
        }

        if (options.Keep)
        {
            Console.WriteLine($"kept benchmark directory: {workRoot}");
        }
        else
        {
            try { Directory.Delete(workRoot, recursive: true); } catch { /* best-effort */ }
        }
    }

    private static double Dot(float[] a, float[] b)
    {
        var sum = 0.0;
        for (var i = 0; i < a.Length; i++) sum += a[i] * b[i];
        return sum;
    }
}
