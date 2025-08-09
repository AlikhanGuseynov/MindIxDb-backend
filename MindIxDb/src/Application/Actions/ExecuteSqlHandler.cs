using MindIxDb.Application.Orchestration;
using MindIxDb.Shared.Utils;

public sealed class ExecuteSqlHandler : IActionHandler
{
    private readonly ISqlExecutor _executor;

    public ExecuteSqlHandler(ISqlExecutor executor)
    {
        _executor = executor;
    }

    public string Type => "ExecuteSql";

    public async Task<StepResult> HandleAsync(Step step, OrchestrationContext ctx, CancellationToken ct)
    {
        var sql = step.Args.GetProperty("sql").GetString() ?? throw new Exception("sql is required");
        var rowLimit = step.Args.TryGetProperty("rowLimit", out var rl) ? rl.GetInt32() : ctx.DefaultRowLimit;

        var safeSql = SqlGuard.EnsureSelectWithLimit(sql, rowLimit);
        var data = await _executor.ExecuteAsync(ctx.DatabaseId, safeSql);

        // ожидается формат: { columns, rows, rowCount, truncated }
        return new StepResult(step.Id, Type, Data: data);
    }
}