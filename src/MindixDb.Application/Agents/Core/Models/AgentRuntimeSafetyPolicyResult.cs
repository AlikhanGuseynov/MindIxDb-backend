namespace MindixDb.Application.Agents.Core.Models;

public class AgentRuntimeSafetyPolicyResult
{
    public bool IsAllowed { get; set; } = true;
    public List<string> Errors { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public int EffectiveRowLimit { get; set; } = 200;
    public int EffectiveTimeoutSeconds { get; set; } = 30;
    public List<string> AllowedToolNames { get; set; } = new();
    public List<AgentToolCategory> AllowedCategories { get; set; } = new();
    public int MaxStepCount { get; set; } = 10;
}
