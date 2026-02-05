namespace MindixDb.Domain.Agents;

public sealed class ControllerInput
{
    public Goal Goal { get; set; } = new();
    public DoneCriteria DoneCriteria { get; set; } = new();
    public Plan Plan { get; set; } = new();
    public StepResultV2 LastStepResult { get; set; } = new();
    public List<string>? RecentFindings { get; set; }
}
