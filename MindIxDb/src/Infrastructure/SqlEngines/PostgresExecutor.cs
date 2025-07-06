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
            return JsonSerializer.Serialize(ToSimpleResult(table));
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
    private static List<Dictionary<string, object>> ToSimpleResult(DataTable table)
    {
        var result = new List<Dictionary<string, object>>();
        foreach (DataRow row in table.Rows)
        {
            var dict = new Dictionary<string, object>();
            foreach (DataColumn col in table.Columns)
            {
                dict[col.ColumnName] = row[col] is DBNull ? null : row[col];
            }
            result.Add(dict);
        }

        return result;
    }
    
    private string BuildConnectionString(Database db, string decryptedPassword)
    {
        return $"Host={db.Host};Port={db.Port};Username={db.Username};Password={decryptedPassword};Database={db.DatabaseName};Pooling=true;SSL Mode=Disable;";
    }
    
    private string Decrypt(string encrypted)
    {
        var bytes = Convert.FromBase64String(encrypted);
        return Encoding.UTF8.GetString(bytes);
    }

}
