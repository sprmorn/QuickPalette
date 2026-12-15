namespace QuickPalette.App.Services;

using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

/// <summary>
/// 轻量 Markdown → WPF FlowDocument 渲染器（零第三方依赖）：
/// 支持标题、段落、粗体/斜体/删除线、行内代码、围栏代码块、无序/有序列表（含一层嵌套）、
/// 引用、分隔线、链接、表格。用于 AI 回复的“渲染后的 Markdown”展示。
/// 仅处理 Markdown 数据，不执行 HTML/脚本；链接只允许 http/https/mailto。
/// </summary>
public static class MarkdownRenderer
{
    private sealed record Context(
        Brush Foreground,
        Brush Secondary,
        Brush Accent,
        Brush CodeBackground,
        Brush Border,
        FontFamily Monospace,
        Action<Uri>? Navigate);

    public static FlowDocument Render(
        string? markdown,
        Brush foreground,
        Brush? secondary = null,
        Brush? accent = null,
        Brush? codeBackground = null,
        Brush? border = null,
        Action<Uri>? navigate = null)
    {
        var ctx = new Context(
            foreground,
            secondary ?? foreground,
            accent ?? foreground,
            codeBackground ?? Brushes.Transparent,
            border ?? foreground,
            new FontFamily("Consolas, Cascadia Mono, Courier New"),
            navigate);

        var document = new FlowDocument
        {
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"),
            FontSize = 13.5,
            Foreground = foreground,
            PagePadding = new Thickness(0),
            ColumnWidth = 10_000,
            TextAlignment = TextAlignment.Left
        };

        var lines = Normalize(markdown).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        RenderBlocks(document.Blocks, lines, ctx);
        if (document.Blocks.Count == 0)
        {
            document.Blocks.Add(new Paragraph(new Run(string.Empty)));
        }
        return document;
    }

    /// <summary>去掉整体包在 ```markdown / ```md 里的大围栏（模型偶发行为），保留真正的代码块。</summary>
    public static string Normalize(string? markdown)
    {
        var text = (markdown ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (text.Length == 0) return string.Empty;
        var lines = text.Split('\n').ToList();
        var first = 0;
        while (first < lines.Count && string.IsNullOrWhiteSpace(lines[first])) first++;
        var last = lines.Count - 1;
        while (last > first && string.IsNullOrWhiteSpace(lines[last])) last--;
        if (first >= last) return text;

        var open = lines[first].Trim();
        var close = lines[last].Trim();
        if ((open.StartsWith("```", StringComparison.Ordinal) || open.StartsWith("~~~", StringComparison.Ordinal)) &&
            open.Length >= 3)
        {
            var fence = open[..3];
            var lang = open[3..].Trim().ToLowerInvariant();
            if ((lang is "markdown" or "md") && close == fence)
            {
                return string.Join('\n', lines.Skip(first + 1).Take(last - first - 1)).Trim();
            }
        }
        return text;
    }

    private static void RenderBlocks(BlockCollection blocks, IReadOnlyList<string> lines, Context ctx)
    {
        var i = 0;
        while (i < lines.Count)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                i++;
                continue;
            }

            var trimmed = line.TrimStart();
            if (TryFence(trimmed, out var fence, out _))
            {
                i = AddCodeBlock(blocks, lines, i, fence, ctx);
                continue;
            }

            if (TryHeading(trimmed, out var level, out var heading))
            {
                AddHeading(blocks, level, heading, ctx);
                i++;
                continue;
            }

            if (IsHorizontalRule(trimmed))
            {
                blocks.Add(new Paragraph
                {
                    Margin = new Thickness(0, 6, 0, 10),
                    BorderBrush = ctx.Border,
                    BorderThickness = new Thickness(0, 0, 0, 1)
                });
                i++;
                continue;
            }

            if (trimmed.StartsWith('>'))
            {
                i = AddBlockquote(blocks, lines, i, ctx);
                continue;
            }

            if (IsTableStart(lines, i))
            {
                i = AddTable(blocks, lines, i, ctx);
                continue;
            }

            if (TryParseListLine(line, out _, out _, out _, out _))
            {
                i = AddList(blocks, lines, i, ctx);
                continue;
            }

            // 段落：连续非空、且不是其他块起始的行
            var start = i;
            i++;
            while (i < lines.Count && !string.IsNullOrWhiteSpace(lines[i]) && !IsBlockStart(lines, i))
            {
                i++;
            }
            var paragraph = new Paragraph
            {
                Margin = new Thickness(0, 0, 0, 9),
                LineHeight = 21
            };
            AddInlines(paragraph.Inlines, string.Join('\n', lines.Skip(start).Take(i - start)), ctx);
            blocks.Add(paragraph);
        }
    }

    private static bool IsBlockStart(IReadOnlyList<string> lines, int index)
    {
        var trimmed = lines[index].TrimStart();
        if (trimmed.Length == 0) return true;
        if (TryFence(trimmed, out _, out _)) return true;
        if (TryHeading(trimmed, out _, out _)) return true;
        if (IsHorizontalRule(trimmed)) return true;
        if (trimmed.StartsWith('>')) return true;
        if (IsTableStart(lines, index)) return true;
        if (TryParseListLine(lines[index], out _, out _, out _, out _)) return true;
        return false;
    }

    private static bool TryFence(string trimmed, out string fence, out string language)
    {
        foreach (var candidate in new[] { "```", "~~~" })
        {
            if (trimmed.StartsWith(candidate, StringComparison.Ordinal))
            {
                fence = candidate;
                language = trimmed[3..].Trim();
                return true;
            }
        }
        fence = string.Empty;
        language = string.Empty;
        return false;
    }

    private static int AddCodeBlock(BlockCollection blocks, IReadOnlyList<string> lines, int start, string fence, Context ctx)
    {
        var sb = new StringBuilder();
        var i = start + 1;
        for (; i < lines.Count; i++)
        {
            if (lines[i].TrimStart().StartsWith(fence, StringComparison.Ordinal))
            {
                i++;
                break;
            }
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(lines[i]);
        }

        var paragraph = new Paragraph
        {
            Margin = new Thickness(0, 4, 0, 10),
            Padding = new Thickness(10, 8, 10, 8),
            Background = ctx.CodeBackground,
            BorderBrush = ctx.Border,
            BorderThickness = new Thickness(1),
            FontFamily = ctx.Monospace,
            FontSize = 12,
            LineHeight = 18
        };
        var code = sb.ToString().TrimEnd('\n');
        var codeLines = code.Split('\n');
        for (var n = 0; n < codeLines.Length; n++)
        {
            if (n > 0) paragraph.Inlines.Add(new LineBreak());
            paragraph.Inlines.Add(new Run(codeLines[n]));
        }
        if (codeLines.Length == 0) paragraph.Inlines.Add(new Run(string.Empty));
        blocks.Add(paragraph);
        return i;
    }

    private static bool TryHeading(string trimmed, out int level, out string text)
    {
        level = 0;
        while (level < trimmed.Length && trimmed[level] == '#') level++;
        if (level is < 1 or > 6 || level >= trimmed.Length || trimmed[level] != ' ')
        {
            level = 0;
            text = string.Empty;
            return false;
        }
        text = trimmed[(level + 1)..].Trim().TrimEnd('#').Trim();
        return text.Length > 0;
    }

    private static void AddHeading(BlockCollection blocks, int level, string text, Context ctx)
    {
        var size = level switch
        {
            1 => 21.0,
            2 => 18.5,
            3 => 16.5,
            4 => 15.0,
            5 => 14.0,
            _ => 13.5
        };
        var p = new Paragraph
        {
            FontSize = size,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, level <= 2 ? 12 : 8, 0, 6),
            LineHeight = size * 1.45
        };
        AddInlines(p.Inlines, text, ctx);
        blocks.Add(p);
    }

    private static bool IsHorizontalRule(string trimmed)
    {
        var compact = trimmed.Replace(" ", string.Empty);
        if (compact.Length < 3) return false;
        var c = compact[0];
        if (c is not ('-' or '*' or '_')) return false;
        foreach (var ch in compact)
        {
            if (ch != c) return false;
        }
        return true;
    }

    private static int AddBlockquote(BlockCollection blocks, IReadOnlyList<string> lines, int start, Context ctx)
    {
        var quoted = new List<string>();
        var i = start;
        while (i < lines.Count)
        {
            var trimmed = lines[i].TrimStart();
            if (!trimmed.StartsWith('>')) break;
            var body = trimmed[1..];
            if (body.StartsWith(' ')) body = body[1..];
            quoted.Add(body);
            i++;
        }
        var p = new Paragraph
        {
            Margin = new Thickness(0, 4, 0, 9),
            Padding = new Thickness(10, 2, 0, 2),
            BorderBrush = ctx.Accent,
            BorderThickness = new Thickness(3, 0, 0, 0),
            LineHeight = 21
        };
        AddInlines(p.Inlines, string.Join('\n', quoted), ctx);
        blocks.Add(p);
        return i;
    }

    private static bool IsTableStart(IReadOnlyList<string> lines, int index)
    {
        if (index + 1 >= lines.Count) return false;
        if (!lines[index].Contains('|') || !lines[index + 1].Contains('|')) return false;
        var header = SplitTableRow(lines[index]);
        var separator = SplitTableRow(lines[index + 1]);
        if (header.Count == 0 || separator.Count == 0) return false;
        foreach (var cell in separator)
        {
            var t = cell.Trim();
            if (t.Length < 3 || t.Trim(':').Length < 1 || t.Trim(':').Any(ch => ch != '-')) return false;
        }
        return true;
    }

    private static List<string> SplitTableRow(string line)
    {
        var t = line.Trim();
        if (t.StartsWith('|')) t = t[1..];
        if (t.EndsWith('|')) t = t[..^1];
        return t.Split('|').Select(x => x.Trim()).ToList();
    }

    private static int AddTable(BlockCollection blocks, IReadOnlyList<string> lines, int start, Context ctx)
    {
        var header = SplitTableRow(lines[start]);
        var columnCount = Math.Max(1, header.Count);
        var alignments = ParseAlignments(SplitTableRow(lines[start + 1]), columnCount);

        var table = new Table
        {
            CellSpacing = 0,
            Margin = new Thickness(0, 5, 0, 10),
            BorderBrush = ctx.Border,
            BorderThickness = new Thickness(0.5)
        };
        for (var c = 0; c < columnCount; c++) table.Columns.Add(new TableColumn());

        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        AddTableRow(group, header, columnCount, alignments, ctx, isHeader: true);

        var i = start + 2;
        while (i < lines.Count && !string.IsNullOrWhiteSpace(lines[i]) && lines[i].Contains('|'))
        {
            AddTableRow(group, SplitTableRow(lines[i]), columnCount, alignments, ctx, isHeader: false);
            i++;
        }
        blocks.Add(table);
        return i;
    }

    private static List<TextAlignment> ParseAlignments(List<string> cells, int count)
    {
        var result = new List<TextAlignment>();
        for (var c = 0; c < count; c++)
        {
            var t = c < cells.Count ? cells[c].Trim() : string.Empty;
            var left = t.StartsWith(':');
            var right = t.EndsWith(':');
            result.Add(left && right ? TextAlignment.Center : right ? TextAlignment.Right : TextAlignment.Left);
        }
        return result;
    }

    private static void AddTableRow(
        TableRowGroup group,
        List<string> cells,
        int columnCount,
        List<TextAlignment> alignments,
        Context ctx,
        bool isHeader)
    {
        var row = new TableRow();
        for (var c = 0; c < columnCount; c++)
        {
            var text = c < cells.Count ? cells[c] : string.Empty;
            var cell = new TableCell
            {
                Padding = new Thickness(7, 5, 7, 5),
                BorderBrush = ctx.Border,
                BorderThickness = new Thickness(0.5),
                Background = isHeader ? WithOpacity(ctx.Accent, 0.18) : Brushes.Transparent
            };
            var p = new Paragraph
            {
                Margin = new Thickness(0),
                TextAlignment = alignments[c],
                FontWeight = isHeader ? FontWeights.SemiBold : FontWeights.Normal
            };
            AddInlines(p.Inlines, text, ctx);
            cell.Blocks.Add(p);
            row.Cells.Add(cell);
        }
        group.Rows.Add(row);
    }

    private static Brush WithOpacity(Brush brush, double opacity)
    {
        if (brush is SolidColorBrush solid)
        {
            var copy = new SolidColorBrush(solid.Color) { Opacity = opacity };
            copy.Freeze();
            return copy;
        }
        return brush;
    }

    private static bool TryParseListLine(string line, out int indent, out bool ordered, out string text, out int number)
    {
        indent = 0;
        ordered = false;
        text = string.Empty;
        number = 1;
        foreach (var ch in line)
        {
            if (ch == ' ') indent++;
            else if (ch == '\t') indent += 4;
            else break;
        }
        var rest = line.TrimStart(' ', '\t');
        if (rest.Length >= 2 && rest[0] is '-' or '*' or '+' && char.IsWhiteSpace(rest[1]))
        {
            text = rest[2..].Trim();
            return text.Length > 0;
        }
        var digits = 0;
        while (digits < rest.Length && char.IsDigit(rest[digits])) digits++;
        if (digits > 0 && digits + 1 < rest.Length && rest[digits] is '.' or ')' &&
            char.IsWhiteSpace(rest[digits + 1]) &&
            int.TryParse(rest[..digits], out number))
        {
            ordered = true;
            text = rest[(digits + 1)..].Trim();
            return text.Length > 0;
        }
        return false;
    }

    private static int AddList(BlockCollection blocks, IReadOnlyList<string> lines, int start, Context ctx)
    {
        if (!TryParseListLine(lines[start], out var baseIndent, out var ordered, out var firstText, out var startNumber))
            return start + 1;

        var list = new List
        {
            MarkerStyle = ordered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
            Margin = new Thickness(0, 3, 0, 8),
            Padding = new Thickness(20, 0, 0, 0)
        };
        if (ordered && startNumber > 1) list.StartIndex = startNumber;
        blocks.Add(list);

        var i = start;
        while (i < lines.Count)
        {
            if (string.IsNullOrWhiteSpace(lines[i]))
            {
                var j = i + 1;
                while (j < lines.Count && string.IsNullOrWhiteSpace(lines[j])) j++;
                if (j < lines.Count && TryParseListLine(lines[j], out var nextIndent, out _, out _, out _) &&
                    nextIndent >= baseIndent)
                {
                    i = j;
                    continue;
                }
                break;
            }

            if (!TryParseListLine(lines[i], out var indent, out var isOrdered, out var text, out _)) break;
            if (indent < baseIndent) break;
            if (indent > baseIndent)
            {
                if (list.ListItems.Count == 0) { i++; continue; }
                var lastItem = list.ListItems.Last();
                i = AddList(lastItem.Blocks, lines, i, ctx);
                continue;
            }
            if (isOrdered != ordered) break;

            var p = new Paragraph { Margin = new Thickness(0, 1, 0, 2), LineHeight = 20 };
            AddInlines(p.Inlines, text, ctx);
            var item = new ListItem(p);
            list.ListItems.Add(item);
            i++;

            // 缩进的续行（非新列表项）归入当前项
            while (i < lines.Count && !string.IsNullOrWhiteSpace(lines[i]) &&
                   !TryParseListLine(lines[i], out _, out _, out _, out _))
            {
                var trimmed = lines[i].TrimStart();
                if (trimmed.StartsWith('>') || TryFence(trimmed, out _, out _) || TryHeading(trimmed, out _, out _) ||
                    IsHorizontalRule(trimmed))
                {
                    break;
                }
                var lead = lines[i].Length - trimmed.Length;
                if (lead <= baseIndent) break;
                p.Inlines.Add(new LineBreak());
                AddInlines(p.Inlines, trimmed, ctx);
                i++;
            }
        }
        return i;
    }

    private static void AddInlines(InlineCollection target, string text, Context ctx)
    {
        var plain = new StringBuilder();
        void Flush()
        {
            if (plain.Length == 0) return;
            target.Add(new Run(plain.ToString()));
            plain.Clear();
        }

        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\\' && i + 1 < text.Length && IsMarkdownEscapable(text[i + 1]))
            {
                plain.Append(text[i + 1]);
                i += 2;
                continue;
            }
            if (c == '\n')
            {
                Flush();
                target.Add(new LineBreak());
                i++;
                continue;
            }
            if (c == '`')
            {
                var ticks = 1;
                while (i + ticks < text.Length && text[i + ticks] == '`') ticks++;
                var close = FindBacktickRun(text, i + ticks, ticks);
                if (close >= 0)
                {
                    Flush();
                    var code = text.Substring(i + ticks, close - i - ticks);
                    if (code.Length > 1 && code[0] == ' ' && code[^1] == ' ') code = code[1..^1];
                    target.Add(new Run(code)
                    {
                        FontFamily = ctx.Monospace,
                        FontSize = 12.5,
                        Background = ctx.CodeBackground
                    });
                    i = close + ticks;
                    continue;
                }
            }
            if (c is '*' or '_')
            {
                var marker = c.ToString();
                if (i + 1 < text.Length && text[i + 1] == c)
                {
                    var end = text.IndexOf(marker + marker, i + 2, StringComparison.Ordinal);
                    if (end > i + 2)
                    {
                        Flush();
                        var bold = new Bold();
                        AddInlines(bold.Inlines, text[(i + 2)..end], ctx);
                        target.Add(bold);
                        i = end + 2;
                        continue;
                    }
                }
                else if ((c != '_' || i == 0 || !IsWordChar(text[i - 1])) &&
                         i + 1 < text.Length && !char.IsWhiteSpace(text[i + 1]))
                {
                    var end = FindItalicClose(text, i + 1, c);
                    if (end > i + 1)
                    {
                        Flush();
                        var italic = new Italic();
                        AddInlines(italic.Inlines, text[(i + 1)..end], ctx);
                        target.Add(italic);
                        i = end + 1;
                        continue;
                    }
                }
            }
            if (c == '~' && i + 1 < text.Length && text[i + 1] == '~')
            {
                var end = text.IndexOf("~~", i + 2, StringComparison.Ordinal);
                if (end > i + 2)
                {
                    Flush();
                    var span = new Span(new Run(text[(i + 2)..end]))
                    {
                        TextDecorations = TextDecorations.Strikethrough
                    };
                    target.Add(span);
                    i = end + 2;
                    continue;
                }
            }
            if (c == '[')
            {
                var closeLabel = text.IndexOf(']', i + 1);
                if (closeLabel > i + 1 && closeLabel + 1 < text.Length && text[closeLabel + 1] == '(')
                {
                    var closeUrl = text.IndexOf(')', closeLabel + 2);
                    if (closeUrl > closeLabel + 2)
                    {
                        var label = text[(i + 1)..closeLabel];
                        var url = text[(closeLabel + 2)..closeUrl].Trim();
                        if (TryCreateSafeUri(url, out var uri))
                        {
                            Flush();
                            var link = new Hyperlink
                            {
                                NavigateUri = uri,
                                Foreground = ctx.Accent
                            };
                            AddInlines(link.Inlines, label, ctx);
                            link.RequestNavigate += (_, args) =>
                            {
                                if (args.Uri is not null) ctx.Navigate?.Invoke(args.Uri);
                            };
                            target.Add(link);
                            i = closeUrl + 1;
                            continue;
                        }
                    }
                }
            }
            plain.Append(c);
            i++;
        }
        Flush();
    }

    private static int FindBacktickRun(string text, int start, int count)
    {
        for (var i = start; i + count <= text.Length; i++)
        {
            if (text[i] != '`') continue;
            var n = 1;
            while (i + n < text.Length && text[i + n] == '`') n++;
            if (n == count) return i;
            i += n - 1;
        }
        return -1;
    }

    private static int FindItalicClose(string text, int start, char marker)
    {
        for (var i = start; i < text.Length; i++)
        {
            if (text[i] != marker) continue;
            if (i + 1 < text.Length && text[i + 1] == marker) { i++; continue; }
            if (i > start && char.IsWhiteSpace(text[i - 1])) continue;
            if (marker == '_' && i + 1 < text.Length && IsWordChar(text[i + 1])) continue;
            return i;
        }
        return -1;
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c);
    private static bool IsMarkdownEscapable(char c) => "\\`*_{}[]()#+-.!>~|".Contains(c);

    private static bool TryCreateSafeUri(string text, out Uri uri)
    {
        uri = null!;
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var parsed)) return false;
        if (parsed.Scheme is not ("http" or "https" or "mailto")) return false;
        uri = parsed;
        return true;
    }
}
