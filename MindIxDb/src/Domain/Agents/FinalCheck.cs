namespace MindixDb.Domain.Agents;

public sealed class FinalCheck
{
    public FinalCheckStatus Status { get; set; }
    public List<string> CompletedCriteria { get; set; } = new();
    public List<string> IncompleteCriteria { get; set; } = new();
}

public enum FinalCheckStatus
{
    Complete,
    Partial,
    Blocked
}
