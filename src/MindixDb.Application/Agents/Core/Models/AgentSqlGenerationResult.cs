namespace MindixDb.Application.Agents.Core.Models;

public class AgentSqlGenerationResult
{
    public string Sql { get; set; } = "select 1;";
    public string ReasoningSummary { get; set; } = string.Empty;
    public List<string> UsedTables { get; set; } = new();
    public List<string> UsedColumns { get; set; } = new();
    public string GenerationMode { get; set; } = "rule-based-schema-aware";
    public List<string> Errors { get; set; } = new();
}
