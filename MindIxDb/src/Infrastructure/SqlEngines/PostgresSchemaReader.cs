using Npgsql;

namespace MindIxDb.Infrastructure.SqlEngines;

public class PostgresSchemaReader : ISchemaReader
{
    public async Task<List<TableSchemaDto>> ReadSchemaAsync(CreateDatabaseReqDto dto)
    {
        var result = new List<TableSchemaDto>();

        var connStr =
            $"Host={dto.Host};Port={dto.Port};Database={dto.DatabaseName};Username={dto.Username};Password={dto.Password}";
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync();

        // 1. Получаем колонки
        var columnsCmd = new NpgsqlCommand(@"
        SELECT
            table_name,
            column_name,
            data_type,
            is_nullable,
            column_default
        FROM information_schema.columns
        WHERE table_schema = 'public'
        ORDER BY table_name, ordinal_position;", conn);

        var reader = await columnsCmd.ExecuteReaderAsync();

        string currentTable = null;
        TableSchemaDto current = null;
        var tableMap = new Dictionary<string, TableSchemaDto>();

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
                tableMap[tableName] = current;
            }

            current.Columns.Add(new ColumnSchemaDto
            {
                Name = reader.GetString(1),
                Type = reader.GetString(2),
                IsPrimaryKey = false,
                IsForeignKey = false
            });
        }

        await reader.CloseAsync();

        // 2. Отмечаем PK
        var pkCmd = new NpgsqlCommand(@"
        SELECT
            tc.table_name,
            kcu.column_name
        FROM information_schema.table_constraints tc
        JOIN information_schema.key_column_usage kcu
          ON tc.constraint_name = kcu.constraint_name
        WHERE tc.constraint_type = 'PRIMARY KEY'
          AND tc.table_schema = 'public';", conn);

        reader = await pkCmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var table = reader.GetString(0);
            var column = reader.GetString(1);

            var col = tableMap[table].Columns.FirstOrDefault(c => c.Name == column);
            if (col != null) col.IsPrimaryKey = true;
        }

        await reader.CloseAsync();

        // 3. Отмечаем FK
        var fkCmd = new NpgsqlCommand(@"
        SELECT
            tc.table_name AS from_table,
            kcu.column_name AS from_column,
            ccu.table_name AS to_table,
            ccu.column_name AS to_column
        FROM information_schema.table_constraints AS tc
        JOIN information_schema.key_column_usage AS kcu
            ON tc.constraint_name = kcu.constraint_name
        JOIN information_schema.constraint_column_usage AS ccu
            ON ccu.constraint_name = tc.constraint_name
        WHERE tc.constraint_type = 'FOREIGN KEY'
          AND tc.table_schema = 'public';", conn);

        reader = await fkCmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var fromTable = reader.GetString(0);
            var fromColumn = reader.GetString(1);
            var toTable = reader.GetString(2);
            var toColumn = reader.GetString(3);
            
            var col = tableMap[fromTable].Columns.FirstOrDefault(c => c.Name == fromColumn);
            if (col != null)
            {
                col.IsForeignKey = true;
                col.ReferenceTable = toTable;
                col.ReferenceColumn = toColumn;
            }

            // ⬅️ Можешь также сохранить to_table и to_column в RelationDto
            // если хочешь визуализировать связи
        }

        return result;
    }
}