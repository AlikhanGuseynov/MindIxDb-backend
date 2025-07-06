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

        return JsonSerializer.Serialize(ToList(table));
    }

    private static List<Dictionary<string, object>> ToList(DataTable table)
    {
        var result = new List<Dictionary<string, object>>();
        foreach (DataRow row in table.Rows)
        {
            var dict = new Dictionary<string, object>();
            foreach (DataColumn col in table.Columns)
                dict[col.ColumnName] = row[col] is DBNull ? null : row[col];
            result.Add(dict);
        }

        return result;
    }
}