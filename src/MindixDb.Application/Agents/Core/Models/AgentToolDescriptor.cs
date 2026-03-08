using MindixDb.Application.Agents.Core;

namespace MindixDb.Application.Agents.Core.Models;

public class AgentToolDescriptor
{
    public string Name { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public AgentToolCategory Category { get; set; } = AgentToolCategory.Other;
    public string Description { get; set; } = string.Empty;
    public string? InputDescription { get; set; }
    public string? OutputDescription { get; set; }
    public string? InputSchemaJson { get; set; }
    public List<AgentStepType> AllowedStepTypes { get; set; } = new();
    public List<string> Tags { get; set; } = new();
    public bool IsEnabled { get; set; } = true;
}
