using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using MindIxDb.Application.Orchestration;

public class StepExecutor : IStepExecutor
{
    private readonly IEnumerable<IActionHandler> _handlers;
    private readonly ILogger<StepExecutor> _logger;

    public StepExecutor(IEnumerable<IActionHandler> handlers, ILogger<StepExecutor> logger)
    {
        _handlers = handlers;
        _logger = logger;
    }

    public async Task<StepExecutionResult> ExecuteWithCheckpointsAsync(
        PlannedStep plannedStep,
        OrchestrationContext ctx,
        List<EdgeCase> predictedEdgeCases,
        CancellationToken ct)
    {
        var step = plannedStep.Step;
        var sw = Stopwatch.StartNew();
        var notes = new List<string>();

        _logger.LogDebug("Executing step {StepId} type={Type}", step.Id, step.Type);

        // Pre-check: verify dependencies are satisfied
        foreach (var dep in plannedStep.DependsOn)
        {
            if (!ctx.Results.ContainsKey(dep))
            {
                var msg = $"Dependency step '{dep}' not found in results (may have failed)";
                _logger.LogWarning("Step {StepId}: {Message}", step.Id, msg);
                return new StepExecutionResult
                {
                    Success = false,
                    Error = msg,
                    Duration = sw.Elapsed
                };
            }
        }

        // Find handler
        var handler = _handlers.FirstOrDefault(h =>
            string.Equals(h.Type, step.Type, StringComparison.OrdinalIgnoreCase));

        if (handler is null)
        {
            var msg = $"No handler for step type '{step.Type}'";
            _logger.LogError("Step {StepId}: {Message}", step.Id, msg);
            return new StepExecutionResult
            {
                Success = false,
                Error = msg,
                Duration = sw.Elapsed
            };
        }

        try
        {
            var result = await handler.HandleAsync(step, ctx, ct);

            // Post-check: validate result for ExecuteSql
            if (string.Equals(step.Type, "ExecuteSql", StringComparison.OrdinalIgnoreCase) && result.Data is string json)
            {
                ValidateSqlResult(json, predictedEdgeCases, notes);
            }

            sw.Stop();
            _logger.LogInformation("Step {StepId} completed in {Duration}ms", step.Id, sw.ElapsedMilliseconds);

            return new StepExecutionResult
            {
                Result = result,
                Success = true,
                Notes = notes,
                Duration = sw.Elapsed
            };
        }
        catch (Exception ex)
        {
            sw.Stop();
            _logger.LogError(ex, "Step {StepId} failed after {Duration}ms: {Error}",
                step.Id, sw.ElapsedMilliseconds, ex.Message);

            return new StepExecutionResult
            {
                Success = false,
                Error = ex.Message,
                Duration = sw.Elapsed
            };
        }
    }

    private static void ValidateSqlResult(
        string json,
        List<EdgeCase> predictedEdgeCases,
        List<string> notes)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            // Check for empty results
            if (root.TryGetProperty("rowCount", out var rc) && rc.GetInt32() == 0)
            {
                notes.Add("Запрос вернул 0 строк. Возможно, данные отсутствуют для указанных условий.");
            }

            // Check for truncation
            if (root.TryGetProperty("truncated", out var tr) && tr.GetBoolean())
            {
                notes.Add("Результат был усечён из-за LIMIT. Полный набор данных больше.");
            }

            // Check for NULL values in results (if NULL_VALUES edge case predicted)
            if (predictedEdgeCases.Any(ec => ec.Code == "NULL_VALUES") &&
                root.TryGetProperty("rows", out var rows) &&
                rows.ValueKind == JsonValueKind.Array)
            {
                var hasNulls = false;
                foreach (var row in rows.EnumerateArray().Take(5))
                {
                    if (row.ValueKind == JsonValueKind.Array &&
                        row.EnumerateArray().Any(v => v.ValueKind == JsonValueKind.Null))
                    {
                        hasNulls = true;
                        break;
                    }
                }

                if (hasNulls)
                {
                    notes.Add("Результат содержит NULL-значения, что может влиять на агрегаты.");
                }
            }
        }
        catch (JsonException)
        {
            notes.Add("Не удалось проанализировать результат SQL-запроса.");
        }
    }
}
