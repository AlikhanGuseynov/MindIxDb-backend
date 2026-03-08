namespace MindixDb.Application.Agents.Core.Models;

public class AgentSqlValidationResult
{
    public bool IsValid { get; set; }
    public string NormalizedSql { get; set; } = string.Empty;
    public string ValidationMode { get; set; } = "sqlguard-readonly";
    public List<string> Errors { get; set; } = new();
}
