using Npgsql;

namespace MindixDb.Infrastructure.SqlEngines;

public class PostgresSchemaReader : ISchemaReader
{
    public async Task<List<TableSchemaDto>> ReadSchemaAsync(CreateDatabaseReqDto dto)
    {
        var result = new List<TableSchemaDto>();

        var connStr =
            $"Host={dto.Host};Port={dto.Port};Database={dto.DatabaseName};Username={dto.Username};Password={dto.Password}";
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync();

        var cmd = new NpgsqlCommand(@"
                SELECT
                    table_name,
                    column_name,
                    data_type,
                    is_nullable,
                    column_default
                FROM information_schema.columns
                WHERE table_schema = 'public'
                ORDER BY table_name, ordinal_position;", conn);

        var reader = await cmd.ExecuteReaderAsync();

        string currentTable = null;
        TableSchemaDto current = null;

        while (await reader.ReadAsync())
        {
            var tableName = reader.GetString(0);
            if (tableName != currentTable)
            {
                currentTable = tableName;
                current = new TableSchemaDto
                {
                    Name = tableName,
                    Columns = new List<ColumnSchemaDto>()
                };
                result.Add(current);
            }

            current.Columns.Add(new ColumnSchemaDto
            {
                Name = reader.GetString(1),
                Type = reader.GetString(2),
                IsPrimaryKey = false, // для упрощения
                IsForeignKey = false
            });
        }

        return result;
    }
}