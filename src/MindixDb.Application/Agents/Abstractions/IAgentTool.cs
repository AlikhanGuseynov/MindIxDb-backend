using MindixDb.Application.Agents.Context;
using MindixDb.Application.Agents.Core;

namespace MindixDb.Application.Agents.Abstractions;

public interface IAgentTool
{
    string Name { get; }
    string Description { get; }

    AgentToolCategory Category => AgentToolCategory.Other;
    IReadOnlyCollection<string> Tags => Array.Empty<string>();
    IReadOnlyCollection<AgentStepType> AllowedStepTypes => Array.Empty<AgentStepType>();
    string? InputDescription => null;
    string? OutputDescription => null;
    string? InputSchemaJson => null;
    bool IsEnabled => true;

    Task<object?> ExecuteAsync(string arguments, AgentExecutionContext context, CancellationToken cancellationToken = default);
}
