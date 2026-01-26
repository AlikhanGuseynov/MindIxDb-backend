using System.Text.Json;
using MindIxDb.Application.Orchestration;
using Xunit;

public class HandlerCompactionTests
{
    [Fact]
    public async Task SummarizeHandler_CompactsTableData()
    {
        var provider = new FakeAiProvider { Response = "ok" };
        var handler = new SummarizeHandler(new FakeAiProviderFactory(provider));

        var rows = Enumerable.Range(1, 11)
            .Select(i => new object?[] { $"row-{i}", i })
            .ToArray();

        var tableJson = JsonSerializer.Serialize(new
        {
            columns = new[] { "id", "value" },
            rows,
            rowCount = rows.Length,
            truncated = false
        });

        var ctx = new OrchestrationContext();
        ctx.Results["s1"] = new StepResult("s1", "ExecuteSql", "table", tableJson);

        using var doc = JsonDocument.Parse("{\"use\":[\"s1\"]}");
        var step = new Step("s2", "Summarize", doc.RootElement);

        await handler.HandleAsync(step, ctx, CancellationToken.None);

        Assert.Contains("\"kind\":\"table\"", provider.LastPrompt);
        Assert.DoesNotContain("row-11", provider.LastPrompt);
    }

    [Fact]
    public async Task ExplainHandler_CompactsTableData()
    {
        var provider = new FakeAiProvider { Response = "ok" };
        var handler = new ExplainHandler(new FakeAiProviderFactory(provider));

        var rows = Enumerable.Range(1, 11)
            .Select(i => new object?[] { $"row-{i}", i })
            .ToArray();

        var tableJson = JsonSerializer.Serialize(new
        {
            columns = new[] { "id", "value" },
            rows,
            rowCount = rows.Length,
            truncated = false
        });

        var ctx = new OrchestrationContext();
        ctx.Results["s1"] = new StepResult("s1", "ExecuteSql", "table", tableJson);

        using var doc = JsonDocument.Parse("{\"sourceStepId\":\"s1\"}");
        var step = new Step("s2", "Explain", doc.RootElement);

        await handler.HandleAsync(step, ctx, CancellationToken.None);

        Assert.Contains("\"kind\":\"table\"", provider.LastPrompt);
        Assert.DoesNotContain("row-11", provider.LastPrompt);
    }
}
