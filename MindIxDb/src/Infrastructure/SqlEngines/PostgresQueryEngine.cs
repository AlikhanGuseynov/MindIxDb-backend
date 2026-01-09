using System.Data;
using System.Text.Json;
using Npgsql;

public class PostgresQueryEngine : IQueryEngine
{
    public async Task<string> ExecuteQueryAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();

        await using var cmd = new NpgsqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync();

        var table = new DataTable();
        table.Load(reader);

        return JsonSerializer.Serialize(ToTableResult(table));
    }

    private static object ToTableResult(DataTable table)
    {
        var columns = new List<object>(table.Columns.Count);
        foreach (DataColumn col in table.Columns)
            columns.Add(new { name = col.ColumnName, type = col.DataType.Name });

        var rows = new List<object?[]>(table.Rows.Count);
        foreach (DataRow row in table.Rows)
        {
            var values = new object?[table.Columns.Count];
            for (var i = 0; i < table.Columns.Count; i++)
                values[i] = row[i] is DBNull ? null : row[i];
            rows.Add(values);
        }

        return new
        {
            columns,
            rows,
            rowCount = table.Rows.Count,
            truncated = false
        };
    }
}
