using System.Text.Json;
using MindIxDb.Domain.Enums;
using MindIxDb.Domain.Entities;

public static class SchemaDraftApplier
{
    public static IReadOnlyList<TableSchemaDto> Apply(
        IReadOnlyList<TableSchemaDto> published,
        IReadOnlyList<SchemaChange> changes)
    {
        var tables = published
            .Select(t => new TableSchemaDto
            {
                Id = t.Id,
                Name = t.Name,
                DisplayName = t.DisplayName,
                Description = t.Description,
                Columns = t.Columns.Select(c => new ColumnSchemaDto
                {
                    Id = c.Id,
                    Name = c.Name,
                    DisplayName = c.DisplayName,
                    Type = c.Type,
                    Description = c.Description,
                    IsPrimaryKey = c.IsPrimaryKey,
                    IsForeignKey = c.IsForeignKey,
                    ReferenceTableId = c.ReferenceTableId,
                    ReferenceColumnId = c.ReferenceColumnId
                }).ToList()
            })
            .ToList();

        foreach (var change in changes.OrderBy(c => c.CreatedAtUtc))
        {
            if (!TryGetTargetIds(change.TargetKey, out var tableId, out var columnId))
            {
                continue;
            }

            var table = tables.FirstOrDefault(t => t.Id == tableId);
            if (table == null)
            {
                continue;
            }

            if (change.TargetType == SchemaChangeTargetType.Table)
            {
                if (change.Property == SchemaChangeProperty.Description)
                {
                    table.Description = DeserializeValue<string?>(change.NewValueJson);
                }
                else if (change.Property == SchemaChangeProperty.DisplayName)
                {
                    table.DisplayName = DeserializeValue<string?>(change.NewValueJson);
                }

                continue;
            }

            if (!columnId.HasValue)
            {
                continue;
            }

            var column = table.Columns.FirstOrDefault(c => c.Id == columnId.Value);
            if (column == null)
            {
                continue;
            }

            switch (change.Property)
            {
                case SchemaChangeProperty.Description:
                    column.Description = DeserializeValue<string?>(change.NewValueJson);
                    break;
                case SchemaChangeProperty.DisplayName:
                    column.DisplayName = DeserializeValue<string?>(change.NewValueJson);
                    break;
                case SchemaChangeProperty.Reference:
                    var reference = DeserializeValue<ReferenceChangeDto>(change.NewValueJson);
                    column.ReferenceTableId = ToNullableInt(reference?.ReferenceTableId);
                    column.ReferenceColumnId = ToNullableInt(reference?.ReferenceColumnId);
                    column.IsForeignKey = column.ReferenceTableId.HasValue && column.ReferenceColumnId.HasValue;
                    break;
            }
        }

        return tables;
    }

    private static T? DeserializeValue<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return default;
        }

        return JsonSerializer.Deserialize<T>(json);
    }

    private static bool TryGetTargetIds(string targetKey, out long tableId, out long? columnId)
    {
        tableId = 0;
        columnId = null;

        var parts = targetKey.Split(':', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || parts[0] != "table")
        {
            return false;
        }

        if (!long.TryParse(parts[1], out tableId))
        {
            return false;
        }

        if (parts.Length >= 4 && parts[2] == "column")
        {
            if (long.TryParse(parts[3], out var parsedColumnId))
            {
                columnId = parsedColumnId;
            }
        }

        return true;
    }

    private static int? ToNullableInt(long? value)
    {
        if (!value.HasValue)
        {
            return null;
        }

        if (value.Value > int.MaxValue || value.Value < int.MinValue)
        {
            throw new CustomException(ErrorCode.CustomText, "Reference id out of range.");
        }

        return (int)value.Value;
    }
}
