using System.Text.Json;
using Xunit;

public class AgentLoopSafetyTests
{
    [Fact]
    public void LlmSafePayload_EnforcesPreviewRowsLimit120()
    {
        var builder = new LlmSafeTablePayloadBuilder();
        var rows = Enumerable.Range(1, 250).Select(i => new object?[] { i, $"row-{i}" }).ToArray();
        var json = JsonSerializer.Serialize(new { columns = new[] { "id", "name" }, rows, rowCount = rows.Length, truncated = false });

        var result = builder.Build(json, 500);

        Assert.True(result.PreviewRows.Count <= 120);
        Assert.Equal(120, result.PreviewRowsLimit);
    }

    [Fact]
    public void LlmSafePayload_AutoSummaryForLargeResults()
    {
        var builder = new LlmSafeTablePayloadBuilder();
        var rows = Enumerable.Range(1, 1100).Select(i => new object?[] { i, i % 2 == 0 ? null : $"row-{i}" }).ToArray();
        var json = JsonSerializer.Serialize(new { columns = new[] { "id", "name" }, rows, rowCount = rows.Length, truncated = true });

        var result = builder.Build(json, 120);

        Assert.NotNull(result.AggregateSummary);
        Assert.NotNull(result.SamplingManifest);
        Assert.Equal(1100, result.RowCount);
    }
}
