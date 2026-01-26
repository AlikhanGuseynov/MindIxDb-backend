using System.Text.Json;

public static class TableDataCompactor
{
    private const int MaxStringLength = 4000;

    public static object? CompactForAi(object? data, int previewRows = 10, int maxCharsPerCell = 120)
    {
        if (data is null) return null;

        if (data is string text)
        {
            if (TryParseTable(text, previewRows, maxCharsPerCell, out var tableCompact))
            {
                return tableCompact;
            }

            return TruncateString(text, MaxStringLength);
        }

        if (data is JsonElement element)
        {
            if (TryCompactTable(element, previewRows, maxCharsPerCell, out var tableCompact))
            {
                return tableCompact;
            }

            if (element.ValueKind == JsonValueKind.String)
            {
                return TruncateString(element.GetString() ?? string.Empty, MaxStringLength);
            }

            return data;
        }

        if (data is JsonDocument document)
        {
            if (TryCompactTable(document.RootElement, previewRows, maxCharsPerCell, out var tableCompact))
            {
                return tableCompact;
            }
        }

        return data;
    }

    private static bool TryParseTable(
        string payload,
        int previewRows,
        int maxCharsPerCell,
        out object? compacted)
    {
        compacted = null;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            return TryCompactTable(doc.RootElement, previewRows, maxCharsPerCell, out compacted);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryCompactTable(
        JsonElement element,
        int previewRows,
        int maxCharsPerCell,
        out object? compacted)
    {
        compacted = null;
        if (element.ValueKind != JsonValueKind.Object) return false;

        if (!element.TryGetProperty("columns", out var columnsEl)) return false;
        if (!element.TryGetProperty("rows", out var rowsEl)) return false;

        var rowCount = element.TryGetProperty("rowCount", out var rowCountEl) && rowCountEl.ValueKind == JsonValueKind.Number
            ? rowCountEl.GetInt32()
            : rowsEl.ValueKind == JsonValueKind.Array
                ? rowsEl.GetArrayLength()
                : 0;

        var truncated = element.TryGetProperty("truncated", out var truncatedEl)
            && truncatedEl.ValueKind == JsonValueKind.True;

        var preview = new List<object?[]>();

        if (rowsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in rowsEl.EnumerateArray().Take(previewRows))
            {
                var values = JsonSerializer.Deserialize<object?[]>(row.GetRawText()) ?? Array.Empty<object?>();
                for (var i = 0; i < values.Length; i++)
                {
                    if (values[i] is string cell)
                    {
                        values[i] = TruncateString(cell, maxCharsPerCell);
                    }
                }

                preview.Add(values);
            }
        }

        compacted = new
        {
            kind = "table",
            columns = JsonSerializer.Deserialize<object>(columnsEl.GetRawText()),
            preview,
            rowCount,
            truncated
        };

        return true;
    }

    private static string TruncateString(string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength) return value;

        return value.Substring(0, maxLength) + "…";
    }
}
