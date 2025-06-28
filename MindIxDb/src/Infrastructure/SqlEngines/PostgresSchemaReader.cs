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
        
        // 0. Получаем oid таблиц
        var tableOidCmd = new NpgsqlCommand(@"
    SELECT c.relname AS table_name, c.oid AS table_id
    FROM pg_class c
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'public' AND c.relkind = 'r';
", conn);

        var oidReader = await tableOidCmd.ExecuteReaderAsync();
        var tableIdMap = new Dictionary<string, int>();

        while (await oidReader.ReadAsync())
        {
            var tableName = oidReader.GetString(0);
            var tableId = (int)oidReader.GetFieldValue<uint>(1);
            tableIdMap[tableName] = tableId;
        }
        await oidReader.CloseAsync();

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
                    Id = tableIdMap.ContainsKey(tableName) ? tableIdMap[tableName] : 0,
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
        src.relname        AS from_table,
        a1.attname         AS from_column,
        tgt.oid            AS to_table_id,
        a2.attnum          AS to_column_id
    FROM
        pg_constraint c
    JOIN pg_class src     ON src.oid = c.conrelid
    JOIN pg_attribute a1  ON a1.attrelid = c.conrelid AND a1.attnum = ANY (c.conkey)
    JOIN pg_class tgt     ON tgt.oid = c.confrelid
    JOIN pg_attribute a2  ON a2.attrelid = c.confrelid AND a2.attnum = ANY (c.confkey)
    WHERE
        c.contype = 'f';", conn);


        reader = await fkCmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var fromTable = reader.GetString(0);
            var fromColumn = reader.GetString(1);
            var toTableId = (int)reader.GetFieldValue<uint>(2);
            var toColumnId = reader.GetInt16(3);     // attnum (smallint)

            var col = tableMap[fromTable].Columns.FirstOrDefault(c => c.Name == fromColumn);
            if (col != null)
            {
                col.IsForeignKey = true;
                col.ReferenceTableId = toTableId;
                col.ReferenceColumnId = toColumnId;
            }
        }


        return result;
    }
}