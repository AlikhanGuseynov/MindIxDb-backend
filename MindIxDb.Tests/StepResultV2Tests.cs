using System.Text.Json;
using MindIxDb.Application.Agents;
using MindIxDb.Application.Orchestration;
using MindixDb.Domain.Agents;
using Xunit;

public class StepResultV2Tests
{
    [Fact]
    public void StepResultAdapter_BuildsLargeDataSummary()
    {
        var tableJson = JsonSerializer.Serialize(new
        {
            columns = new[]
            {
                new { name = "region", type = "text" },
                new { name = "amount", type = "numeric" }
            },
            rows = new object?[]
            {
                new object?[] { "EMEA", 10 },
                new object?[] { "APAC", 20 },
                new object?[] { "EMEA", 30 }
            },
            rowCount = 1500,
            truncated = false
        });

        var stepResult = new StepResult("s1", "ExecuteSql", Data: tableJson);
        var result = StepResultAdapter.FromStepResult(stepResult);

        Assert.Equal(1500, result.RowCount);
        Assert.Equal(StepResultDataVolume.Large, result.DataVolume);
        Assert.NotNull(result.SummaryTables);
        Assert.True(result.PreviewRows?.Count <= 120);
    }

    [Fact]
    public void StepResultAdapter_FlagsErrorWhenExceptionProvided()
    {
        var result = StepResultAdapter.FromStepResult(null, new InvalidOperationException("boom"));

        Assert.Contains(StepResultQualityFlag.Error, result.QualityFlags);
    }

    [Fact]
    public void StepResultQualityEvaluator_FlagsWeakSignalForSmallRowCount()
    {
        var result = new StepResultV2
        {
            RowCount = 3,
            Schema = new List<StepResultColumnSchema>(),
            PreviewRows = new List<object?[]>(),
            DataVolume = StepResultDataVolume.Small
        };

        var flags = StepResultQualityEvaluator.Evaluate(result, hasError: false);

        Assert.Contains(StepResultQualityFlag.WeakSignal, flags);
    }
}
