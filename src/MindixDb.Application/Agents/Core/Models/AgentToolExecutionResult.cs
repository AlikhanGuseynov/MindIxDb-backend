namespace MindixDb.Application.Agents.Core.Models;

public class AgentToolExecutionResult
{
    public bool Succeeded { get; set; }
    public string OutputKind { get; set; } = AgentOutputKind.Other;
    public string PayloadJson { get; set; } = "{}";
    public string? Error { get; set; }
    public double DurationMs { get; set; }
}
