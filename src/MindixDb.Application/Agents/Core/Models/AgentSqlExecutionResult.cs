namespace MindixDb.Application.Agents.Core.Models;

public class AgentSqlExecutionResult
{
    public string ExecutedSql { get; set; } = string.Empty;
    public List<string> Columns { get; set; } = new();
    public List<object?[]> Rows { get; set; } = new();
    public int RowCount { get; set; }
    public bool Truncated { get; set; }
    public string ExecutionMode { get; set; } = "database";
    public int? EffectiveRowLimit { get; set; }
    public int? EffectiveTimeoutSeconds { get; set; }
    public List<string> Errors { get; set; } = new();
}
