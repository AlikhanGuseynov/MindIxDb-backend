using MindIxDb.Application.Orchestration;
using MindIxDb.Shared.Utils;

public sealed class SqlExecutionTool : ISqlExecutionTool
{
    private readonly ISqlExecutor _sqlExecutor;

    public SqlExecutionTool(ISqlExecutor sqlExecutor)
    {
        _sqlExecutor = sqlExecutor;
    }

    public Task<string> ExecuteAsync(
        AgentExecutionContext context,
        AgentExecutionStep step,
        AgentToolRequest request,
        CancellationToken ct)
    {
        var safeSql = SqlGuard.EnsureSelectWithLimit(request.Sql, request.RowLimit);
        return _sqlExecutor.ExecuteAsync(context.DatabaseId, safeSql);
    }
}
