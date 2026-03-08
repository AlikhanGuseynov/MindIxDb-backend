using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Core;

public class AgentToolDescriptorProvider : IAgentToolDescriptorProvider
{
    private readonly ILogger<AgentToolDescriptorProvider> _logger;
    private readonly AgentToolRegistry _toolRegistry;

    public AgentToolDescriptorProvider(AgentToolRegistry toolRegistry, ILogger<AgentToolDescriptorProvider> logger)
    {
        _toolRegistry = toolRegistry;
        _logger = logger;
    }

    public IReadOnlyCollection<AgentToolDescriptor> GetDescriptors(bool enabledOnly = true, AgentToolCategory? category = null)
    {
        var descriptors = _toolRegistry.GetDescriptors(enabledOnly, category);

        var categories = descriptors
            .Select(descriptor => descriptor.Category)
            .Distinct()
            .OrderBy(value => value)
            .Select(value => value.ToString())
            .ToArray();

        _logger.LogInformation(
            "AgentToolDescriptorProvider returned {Count} descriptor(s). Categories: {Categories}",
            descriptors.Count,
            categories.Length == 0 ? "none" : string.Join(", ", categories));

        return descriptors;
    }
}
