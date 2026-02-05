namespace MindixDb.Domain.Agents;

public sealed class FinalCheck
{
    public FinalCheckStatus Status { get; set; }
    public List<string> CompletedCriteria { get; set; } = new();
    public List<string> IncompleteCriteria { get; set; } = new();
    public List<string>? Blockers { get; set; }
    public List<string>? Evidence { get; set; }
    public DateTime GeneratedAtUtc { get; set; }
}

public enum FinalCheckStatus
{
    Complete,
    Partial,
    Blocked
}
