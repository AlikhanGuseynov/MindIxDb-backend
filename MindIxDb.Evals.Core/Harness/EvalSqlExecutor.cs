using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MindIxDb.Evals.Core.Harness;

/// <summary>
/// Подмена ISqlExecutor для eval-прогона: выполняет SQL, сгенерированный агентом,
/// против засеянной in-memory SQLite базы сценария. Возвращает JSON ровно в том же
/// формате, что и боевой PostgresQueryEngine (columns/rows/rowCount/truncated),
/// чтобы оркестратор и интерпретатор работали без изменений.
///
/// SqlGuard (SELECT-only + LIMIT) выполняется выше, в боевом SqlExecutionTool, — он сохранён.
/// </summary>
public sealed class EvalSqlExecutor : ISqlExecutor
{
    private readonly EvalRunContext _run;

    public EvalSqlExecutor(EvalRunContext run)
    {
        _run = run;
    }

    public async Task<string> ExecuteAsync(long databaseId, string sql)
    {
        await using var cmd = _run.Connection.CreateCommand();
        cmd.CommandText = sql;
        await using var reader = await cmd.ExecuteReaderAsync();

        var fieldCount = reader.FieldCount;

        var columns = new List<object>(fieldCount);
        for (var i = 0; i < fieldCount; i++)
        {
            columns.Add(new
            {
                name = reader.GetName(i),
                type = reader.GetDataTypeName(i)
            });
        }

        var rows = new List<object?[]>();
        while (await reader.ReadAsync())
        {
            var values = new object?[fieldCount];
            for (var i = 0; i < fieldCount; i++)
                values[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            rows.Add(values);
        }

        return JsonSerializer.Serialize(new
        {
            columns,
            rows,
            rowCount = rows.Count,
            truncated = false
        });
    }
}
