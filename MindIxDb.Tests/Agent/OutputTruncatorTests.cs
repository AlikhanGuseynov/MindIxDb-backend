using MindIxDb.Application.Agent.Context;
using MindIxDb.Application.Agent.Protocol;

namespace MindIxDb.Tests.Agent;

public class OutputTruncatorTests
{
    [Fact]
    public void Short_text_passes_through_untouched()
    {
        var (text, truncated) = OutputTruncator.Truncate("небольшой результат");

        Assert.Equal("небольшой результат", text);
        Assert.False(truncated);
    }

    /// <summary>
    /// Хвост сохраняется намеренно: в результатах запросов там обычно итоги,
    /// и обрезка «по первым N символам» их бы потеряла.
    /// </summary>
    [Fact]
    public void Long_text_keeps_head_and_tail()
    {
        var source = new string('a', 5_000) + "ИТОГО";

        var (text, truncated) = OutputTruncator.Truncate(source, maxChars: 1_000);

        Assert.True(truncated);
        Assert.True(text.Length < source.Length);
        Assert.StartsWith("aaa", text);
        Assert.EndsWith("ИТОГО", text);
        Assert.Contains("обрезано", text);
    }

    [Fact]
    public void Truncation_marker_reports_original_length()
    {
        var (text, _) = OutputTruncator.Truncate(new string('x', 9_999), maxChars: 100);

        Assert.Contains("9999", text);
    }
}

public class TokenEstimatorTests
{
    [Fact]
    public void Estimate_grows_with_content_size()
    {
        var small = TokenEstimator.Estimate(new UserMessageItem("коротко"));
        var large = TokenEstimator.Estimate(new UserMessageItem(new string('a', 4_000)));

        Assert.True(large > small);
    }

    [Fact]
    public void Estimate_of_empty_history_is_zero()
    {
        Assert.Equal(0, TokenEstimator.Estimate(Array.Empty<ThreadItem>()));
    }
}
