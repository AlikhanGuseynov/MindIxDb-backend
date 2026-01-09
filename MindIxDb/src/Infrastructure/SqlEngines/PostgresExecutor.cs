using System.Data;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;
using Npgsql;

public class PostgresExecutor : ISqlExecutor
{
    private readonly AppDbContext _db;

    public PostgresExecutor(AppDbContext db)
    {
        _db = db;
    }

    public async Task<string> ExecuteAsync(long databaseId, string sql)
    {
        // 1. Получаем подключение к внешней базе из базы проекта
        var database = await _db.Databases
                           .AsNoTracking()
                           .FirstOrDefaultAsync(d => d.Id == databaseId)
                       ?? throw new Exception("База данных не найдена");

        var password = Decrypt(database.PasswordEncrypted);
        var connectionString = BuildConnectionString(database, password);

        // 2. Выполняем SQL-запрос
        try
        {
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync();

            await using var cmd = new NpgsqlCommand(sql, conn);
            await using var reader = await cmd.ExecuteReaderAsync();

            var table = new DataTable();
            table.Load(reader);

            // 3. Преобразуем в JSON
            return JsonSerializer.Serialize(ToTableResult(table));
        }
        catch (Exception ex)
        {
            // 4. Возвращаем ошибку в читаемом виде
            return JsonSerializer.Serialize(new
            {
                error = "Ошибка при выполнении SQL-запроса",
                detail = ex.Message
            });
        }
    }

    // Упрощённый формат: List<Dictionary<string, object>>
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

    private string BuildConnectionString(Database db, string decryptedPassword)
    {
        return
            $"Host={db.Host};Port={db.Port};Username={db.Username};Password={decryptedPassword};Database={db.DatabaseName};Pooling=true;SSL Mode=Disable;";
    }

    private string Decrypt(string encrypted)
    {
        var bytes = Convert.FromBase64String(encrypted);
        return Encoding.UTF8.GetString(bytes);
    }
}
