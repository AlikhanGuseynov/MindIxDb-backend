namespace MindixDb.Application.Agents.Core.Models;

public class AgentRunTrace
{
    public Guid RunId { get; set; }
    public long ChatId { get; set; }
    public Guid UserId { get; set; }
    public string PlannerMode { get; set; } = string.Empty;
    public string RuntimeMode { get; set; } = string.Empty;
    public DateTime StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public AgentRunStatus Status { get; set; } = AgentRunStatus.Failed;
    public int ErrorCount { get; set; }
    public int StepCount { get; set; }
    public Dictionary<string, object?> Metadata { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
