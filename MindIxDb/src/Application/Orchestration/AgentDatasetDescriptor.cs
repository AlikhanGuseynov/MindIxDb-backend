using System.Text.Json;

namespace MindIxDb.Application.Orchestration;

public sealed record AgentDatasetColumnDescriptor(string Name, string? Type);

public sealed record AgentDatasetDescriptor(
    string StepId,
    IReadOnlyList<AgentDatasetColumnDescriptor> Columns,
    int RowCount);

public static class AgentDatasetDescriptorExtractor
{
    public static bool TryExtract(string stepId, object? data, out AgentDatasetDescriptor? descriptor)
    {
        descriptor = null;

        var rawJson = data switch
        {
            string json when !string.IsNullOrWhiteSpace(json) => json,
            JsonElement element => element.GetRawText(),
            _ => null
        };

        if (string.IsNullOrWhiteSpace(rawJson))
            return false;

        try
        {
            using var document = JsonDocument.Parse(rawJson);
            var root = document.RootElement;
            if (!root.TryGetProperty("columns", out var columnsElement) || columnsElement.ValueKind != JsonValueKind.Array)
                return false;

            var columns = new List<AgentDatasetColumnDescriptor>();
            foreach (var columnElement in columnsElement.EnumerateArray())
            {
                if (columnElement.ValueKind == JsonValueKind.String)
                {
                    var name = columnElement.GetString();
                    if (!string.IsNullOrWhiteSpace(name))
                        columns.Add(new AgentDatasetColumnDescriptor(name, null));
                    continue;
                }

                if (columnElement.ValueKind == JsonValueKind.Object &&
                    columnElement.TryGetProperty("name", out var nameElement))
                {
                    var name = nameElement.GetString();
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        var type = columnElement.TryGetProperty("type", out var typeElement)
                            ? typeElement.GetString()
                            : null;
                        columns.Add(new AgentDatasetColumnDescriptor(name, type));
                    }
                }
            }

            if (columns.Count == 0)
                return false;

            var rowCount = root.TryGetProperty("rowCount", out var rowCountElement) &&
                           rowCountElement.ValueKind == JsonValueKind.Number
                ? rowCountElement.GetInt32()
                : 0;

            descriptor = new AgentDatasetDescriptor(stepId, columns, rowCount);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
