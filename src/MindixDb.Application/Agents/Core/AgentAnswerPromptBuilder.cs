using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Context;

namespace MindixDb.Application.Agents.Core;

public class AgentAnswerPromptBuilder
{
    private const int MaxRelevantTables = 10;
    private const int MaxPreviewRows = 5;
    private const int MaxPreviewColumns = 12;
    private const int MaxCellLength = 120;
    private const int MaxPreviewPayloadChars = 2000;

    private readonly ILogger<AgentAnswerPromptBuilder> _logger;

    public AgentAnswerPromptBuilder(ILogger<AgentAnswerPromptBuilder> logger)
    {
        _logger = logger;
    }

    public AgentAnswerPrompt Build(AgentExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var sb = new StringBuilder();
        sb.AppendLine("You are a data assistant. Provide a concise final answer for the user.");
        sb.AppendLine("Use plain language. Mention key numbers and caveats only.");
        sb.AppendLine();

        sb.AppendLine("User question:");
        sb.AppendLine(context.UserMessage);
        sb.AppendLine();

        sb.AppendLine("Detected intent:");
        sb.AppendLine(context.DetectedIntent ?? "unknown");
        sb.AppendLine();

        sb.AppendLine("Executed SQL:");
        sb.AppendLine(context.ValidatedSql ?? context.GeneratedSql ?? "not available");
        sb.AppendLine();

        var relevantTables = context.GeneratedTables.Count > 0 ? context.GeneratedTables : context.RelevantTables;
        if (relevantTables.Count > 0)
        {
            sb.AppendLine("Relevant tables:");
            foreach (var table in relevantTables.Take(MaxRelevantTables))
                sb.AppendLine($"- {table}");
            sb.AppendLine();
        }

        var preview = BuildResultPreview(context.QueryResult);
        sb.AppendLine("Query result preview:");
        sb.AppendLine(preview);
        sb.AppendLine();

        if (context.ResultRowCount.HasValue)
            sb.AppendLine($"Row count: {context.ResultRowCount.Value}");

        if (context.ResultTruncated.HasValue)
            sb.AppendLine($"Truncated: {(context.ResultTruncated.Value ? "yes" : "no")}");

        sb.AppendLine();
        sb.AppendLine("Write a clear response in 3-6 sentences. If data is missing, say so briefly.");

        var prompt = sb.ToString();
        var tokenEstimate = Math.Max(1, prompt.Length / 4);

        _logger.LogInformation(
            "Agent answer prompt built. RunId: {RunId}, ChatId: {ChatId}, PromptLength: {PromptLength}, PromptTokenEstimate: {PromptTokenEstimate}, PreviewRows: {PreviewRows}",
            context.RunId,
            context.ChatId,
            prompt.Length,
            tokenEstimate,
            preview.Split('\n').Count(line => line.StartsWith("- row", StringComparison.Ordinal)));

        return new AgentAnswerPrompt
        {
            Prompt = prompt,
            PromptCharLength = prompt.Length,
            PromptTokenEstimate = tokenEstimate
        };
    }

    private static string BuildResultPreview(string? queryResult)
    {
        if (string.IsNullOrWhiteSpace(queryResult))
            return "No query result payload available.";

        try
        {
            using var doc = JsonDocument.Parse(queryResult);
            var root = doc.RootElement;

            var columns = ExtractColumns(root).Take(MaxPreviewColumns).ToList();
            var rows = ExtractRows(root).Take(MaxPreviewRows).ToList();

            if (columns.Count == 0 && rows.Count == 0)
                return "Result payload parsed but no columns/rows were found.";

            var sb = new StringBuilder();
            if (columns.Count > 0)
                sb.AppendLine("Columns: " + string.Join(", ", columns));

            var serializedChars = 0;
            for (var i = 0; i < rows.Count; i++)
            {
                var line = $"- row{i + 1}: [{string.Join(", ", rows[i].Select(FormatCell))}]";
                if (serializedChars + line.Length > MaxPreviewPayloadChars)
                {
                    sb.AppendLine("- preview truncated due to safety limits");
                    break;
                }

                sb.AppendLine(line);
                serializedChars += line.Length;
            }

            return sb.ToString().TrimEnd();
        }
        catch
        {
            return queryResult.Length <= MaxPreviewPayloadChars
                ? queryResult
                : queryResult[..MaxPreviewPayloadChars] + "...";
        }
    }

    private static List<string> ExtractColumns(JsonElement root)
    {
        var columns = new List<string>();
        if (!root.TryGetProperty("columns", out var columnsEl) || columnsEl.ValueKind != JsonValueKind.Array)
            return columns;

        foreach (var col in columnsEl.EnumerateArray())
        {
            if (col.ValueKind == JsonValueKind.String)
            {
                var value = col.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                    columns.Add(value);
                continue;
            }

            if (col.ValueKind == JsonValueKind.Object && col.TryGetProperty("name", out var nameEl))
            {
                var name = nameEl.GetString();
                if (!string.IsNullOrWhiteSpace(name))
                    columns.Add(name);
            }
        }

        return columns;
    }

    private static List<List<object?>> ExtractRows(JsonElement root)
    {
        var rows = new List<List<object?>>();
        if (!root.TryGetProperty("rows", out var rowsEl) || rowsEl.ValueKind != JsonValueKind.Array)
            return rows;

        foreach (var row in rowsEl.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Array)
                continue;

            var values = new List<object?>();
            foreach (var cell in row.EnumerateArray())
                values.Add(GetJsonValue(cell));

            rows.Add(values);
        }

        return rows;
    }

    private static object? GetJsonValue(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.Null => null,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => element.TryGetInt64(out var l) ? l : element.GetDouble(),
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Object => "{...}",
            JsonValueKind.Array => "[...]",
            _ => element.GetRawText()
        };
    }

    private static string FormatCell(object? value)
    {
        if (value is null)
            return "null";

        if (value is byte[])
            return "[binary]";

        var str = value.ToString() ?? string.Empty;
        if (str.Length > MaxCellLength)
            return str[..MaxCellLength] + "...";

        return str.Replace('\n', ' ').Replace('\r', ' ');
    }
}

public class AgentAnswerPrompt
{
    public required string Prompt { get; init; }
    public int PromptCharLength { get; init; }
    public int PromptTokenEstimate { get; init; }
}
