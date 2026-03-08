namespace MindixDb.Application.Agents.Core.Models;

public class AgentStepOutputReference
{
    public string SourceStepId { get; set; } = string.Empty;
    public string SourceOutputKind { get; set; } = AgentOutputKind.Other;
    public string Purpose { get; set; } = string.Empty;
    public bool IsRequired { get; set; } = true;
}
