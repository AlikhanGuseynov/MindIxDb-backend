namespace MindixDb.Application.Agents.Core.Models;

public class AgentResponseResult
{
    public string FinalAnswer { get; set; } = string.Empty;
    public string SummaryText { get; set; } = string.Empty;
    public string? IncludedSql { get; set; }
    public List<string> IncludedTables { get; set; } = new();
    public List<string> IncludedColumns { get; set; } = new();
    public object? ResultPreview { get; set; }
    public string ResponseMode { get; set; } = "deterministic-context";
    public List<string> Errors { get; set; } = new();
}
