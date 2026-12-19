namespace QuickPalette.Screenshot.Model;

/// <summary>OCR 得到的一个文字行框（像素坐标）。</summary>
public sealed record ScreenshotTextLine(string Text, double X, double Y, double Width, double Height);

/// <summary>合并后的可翻译文字块；LineIndexes 指向输入行列表下标，Id 从 1 开始。</summary>
public sealed record ScreenshotTextBlock(
    int Id,
    IReadOnlyList<int> LineIndexes,
    string Text,
    double X,
    double Y,
    double Width,
    double Height);

/// <summary>
/// 把 OCR 的逐行文字框按几何关系合并为段落块：同行分栏不合并，跨栏不合并；
/// 相邻、同列、重叠且行距小的行合成一块，便于整段翻译而不是逐行翻译。
/// </summary>
public static class ScreenshotTextBlockBuilder
{
    public static IReadOnlyList<ScreenshotTextBlock> Build(IReadOnlyList<ScreenshotTextLine> lines)
    {
        if (lines is null || lines.Count == 0) return Array.Empty<ScreenshotTextBlock>();

        var candidates = new List<(ScreenshotTextLine Line, int Index)>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var text = (line.Text ?? string.Empty).Trim();
            if (text.Length == 0 || line.Width <= 1 || line.Height <= 1) continue;
            if (!text.Any(char.IsLetter)) continue; // 纯数字/标点/图标不送翻译
            candidates.Add((line with { Text = text }, i));
        }

        var ordered = candidates.OrderBy(c => c.Line.Y).ThenBy(c => c.Line.X).ToList();
        var builders = new List<Builder>();
        foreach (var (line, index) in ordered)
        {
            Builder? best = null;
            var bestScore = double.MaxValue;
            foreach (var builder in builders)
            {
                var score = MergeScore(builder.Last, line);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = builder;
                }
            }

            if (best is null)
            {
                builders.Add(new Builder(line, index));
            }
            else
            {
                best.Add(line, index);
            }
        }

        var result = new List<ScreenshotTextBlock>(builders.Count);
        var id = 1;
        foreach (var b in builders.OrderBy(b => b.Top).ThenBy(b => b.Left))
        {
            result.Add(new ScreenshotTextBlock(id++, b.LineIndexes, b.JoinedText, b.Left, b.Top, b.Width, b.Height));
        }
        return result;
    }

    private static double MergeScore(ScreenshotTextLine last, ScreenshotTextLine next)
    {
        if (StartsNewParagraph(last.Text, next.Text)) return double.MaxValue;

        var maxHeight = Math.Max(last.Height, next.Height);
        var minHeight = Math.Min(last.Height, next.Height);
        if (minHeight / maxHeight < 0.45) return double.MaxValue;

        var gap = next.Y - (last.Y + last.Height);
        if (gap < -last.Height * 0.35) return double.MaxValue;
        if (gap > maxHeight * 0.85 + 1.5) return double.MaxValue;

        var overlap = Math.Min(last.X + last.Width, next.X + next.Width) - Math.Max(last.X, next.X);
        if (overlap < Math.Min(last.Width, next.Width) * 0.5) return double.MaxValue;

        return Math.Max(0, gap) + Math.Abs(next.X - last.X) * 0.12;
    }

    /// <summary>
    /// 英文等拉丁文字换行通常接小写；下一行以大写开头通常是新的标题/句子，
    /// 不应把几段 UI 文案硬合成一块。中文按句末标点断句。
    /// </summary>
    private static bool StartsNewParagraph(string lastText, string nextText)
    {
        var prev = (lastText ?? string.Empty).TrimEnd();
        var next = (nextText ?? string.Empty).TrimStart();
        if (prev.Length == 0 || next.Length == 0) return true;
        var prevLast = prev[^1];
        var nextFirst = next.TrimStart('"', '\'', '(', '[', '{', '“', '‘', '（', '【').FirstOrDefault();
        if (nextFirst == '\0') nextFirst = next[0];

        if (prevLast is '。' or '！' or '？' or '；' || nextFirst is '•' or '·' or '▪' or '●') return true;
        if (IsCjk(prevLast) || IsCjk(nextFirst)) return false;
        return char.IsUpper(nextFirst);
    }

    private static bool IsCjk(char c) => c is >= '\u4E00' and <= '\u9FFF' or >= '\u3400' and <= '\u4DBF';

    private sealed class Builder
    {
        private readonly List<int> _lineIndexes = new();
        private readonly List<string> _parts = new();
        public ScreenshotTextLine Last { get; private set; }
        public double Left { get; private set; }
        public double Top { get; private set; }
        public double Right { get; private set; }
        public double Bottom { get; private set; }
        public double Width => Right - Left;
        public double Height => Bottom - Top;
        public IReadOnlyList<int> LineIndexes => _lineIndexes;
        public string JoinedText => JoinParts(_parts);

        public Builder(ScreenshotTextLine first, int index)
        {
            Last = first;
            Left = first.X;
            Top = first.Y;
            Right = first.X + first.Width;
            Bottom = first.Y + first.Height;
            _lineIndexes.Add(index);
            _parts.Add(first.Text.Trim());
        }

        public void Add(ScreenshotTextLine line, int index)
        {
            Last = line;
            Left = Math.Min(Left, line.X);
            Top = Math.Min(Top, line.Y);
            Right = Math.Max(Right, line.X + line.Width);
            Bottom = Math.Max(Bottom, line.Y + line.Height);
            _lineIndexes.Add(index);
            _parts.Add(line.Text.Trim());
        }

        private static string JoinParts(IReadOnlyList<string> parts)
        {
            if (parts.Count == 0) return string.Empty;
            var result = parts[0];
            for (var i = 1; i < parts.Count; i++)
            {
                var next = parts[i];
                if (next.Length == 0) continue;
                var lastChar = result.Length > 0 ? result[^1] : ' ';
                var firstChar = next[0];
                var needSpace = IsWordChar(lastChar) && IsWordChar(firstChar) &&
                                !IsCjk(lastChar) && !IsCjk(firstChar);
                result += needSpace ? " " + next : next;
            }
            return result;
        }

        private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '-' or '\'' or '’';
    }
}
