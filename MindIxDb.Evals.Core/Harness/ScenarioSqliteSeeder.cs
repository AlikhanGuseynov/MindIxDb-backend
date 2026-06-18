using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Evals.Core.Harness;

/// <summary>
/// Создаёт in-memory SQLite базу из схемы и сид-данных сценария.
/// Возвращает ОТКРЫТОЕ соединение — данные живут, пока оно открыто (за закрытие отвечает вызывающий).
/// </summary>
public static class ScenarioSqliteSeeder
{
    public static SqliteConnection Seed(GoldenScenario scenario)
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        foreach (var table in scenario.Schema)
        {
            CreateTable(connection, table);
            InsertRows(connection, table);
        }

        return connection;
    }

    private static void CreateTable(SqliteConnection connection, TableSpec table)
    {
        var columns = table.Columns.Select(c =>
        {
            var def = $"\"{c.Name}\" {NormalizeType(c.Type)}";
            if (c.PrimaryKey)
                def += " PRIMARY KEY";
            return def;
        });

        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"CREATE TABLE \"{table.Name}\" ({string.Join(", ", columns)});";
        cmd.ExecuteNonQuery();
    }

    private static void InsertRows(SqliteConnection connection, TableSpec table)
    {
        if (table.Rows.Count == 0)
            return;

        var columnNames = table.Columns.Select(c => c.Name).ToList();

        using var transaction = connection.BeginTransaction();
        foreach (var row in table.Rows)
        {
            var sb = new StringBuilder();
            sb.Append($"INSERT INTO \"{table.Name}\" (");
            sb.Append(string.Join(", ", columnNames.Select(n => $"\"{n}\"")));
            sb.Append(") VALUES (");
            sb.Append(string.Join(", ", columnNames.Select((_, i) => $"@p{i}")));
            sb.Append(");");

            using var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = sb.ToString();

            for (var i = 0; i < columnNames.Count; i++)
            {
                row.TryGetValue(columnNames[i], out var raw);
                cmd.Parameters.AddWithValue($"@p{i}", Normalize(raw) ?? DBNull.Value);
            }

            cmd.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static string NormalizeType(string type)
    {
        var upper = type.Trim().ToUpperInvariant();
        return upper switch
        {
            "INT" or "INTEGER" or "BIGINT" or "SMALLINT" => "INTEGER",
            "REAL" or "FLOAT" or "DOUBLE" or "DECIMAL" or "NUMERIC" => "REAL",
            "BOOL" or "BOOLEAN" => "INTEGER",
            _ => "TEXT"
        };
    }

    /// <summary>Значения из JSON приходят как JsonElement — приводим к CLR-типу для SQLite-параметра.</summary>
    private static object? Normalize(object? value)
    {
        if (value is null)
            return null;

        if (value is JsonElement element)
        {
            return element.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.True => 1L,
                JsonValueKind.False => 0L,
                JsonValueKind.Number => element.TryGetInt64(out var l) ? l : element.GetDouble(),
                JsonValueKind.String => element.GetString(),
                _ => element.ToString()
            };
        }

        return value;
    }
}
