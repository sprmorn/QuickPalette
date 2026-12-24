using QuickPalette.Domain.Models;
using QuickPalette.Domain.Services;

namespace QuickPalette.Domain.Tests;

public class AiCustomPromptSanitizerTests
{
    [Fact]
    public void Normalize_TrimsAndDropsEmptyItems()
    {
        var result = AiCustomPromptSanitizer.Normalize(new[]
        {
            new AiCustomPrompt { Name = "  解释图中代码  ", Prompt = "  假如你是资深程序员，帮我看看这段代码  " },
            new AiCustomPrompt { Name = "   ", Prompt = "没有名称" },
            new AiCustomPrompt { Name = "没有提示词", Prompt = "   " }
        });

        var item = Assert.Single(result);
        Assert.Equal("解释图中代码", item.Name);
        Assert.Equal("假如你是资深程序员，帮我看看这段代码", item.Prompt);
        Assert.False(string.IsNullOrWhiteSpace(item.Id));
    }

    [Fact]
    public void Normalize_ClipsNameAndPromptToLimits()
    {
        var result = AiCustomPromptSanitizer.Normalize(new[]
        {
            new AiCustomPrompt
            {
                Name = new string('名', AiCustomPromptSanitizer.MaxNameChars + 5),
                Prompt = new string('词', AiCustomPromptSanitizer.MaxPromptChars + 5)
            }
        });

        var item = Assert.Single(result);
        Assert.Equal(AiCustomPromptSanitizer.MaxNameChars, item.Name.Length);
        Assert.Equal(AiCustomPromptSanitizer.MaxPromptChars, item.Prompt.Length);
    }

    [Fact]
    public void Normalize_CapsCountAndRepairsDuplicateIds()
    {
        var source = Enumerable.Range(0, AiCustomPromptSanitizer.MaxCount + 5)
            .Select(i => new AiCustomPrompt { Id = "same", Name = "名称" + i, Prompt = "提示词" + i })
            .ToList();

        var result = AiCustomPromptSanitizer.Normalize(source);

        Assert.Equal(AiCustomPromptSanitizer.MaxCount, result.Count);
        Assert.Equal(result.Count, result.Select(r => r.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }
}
