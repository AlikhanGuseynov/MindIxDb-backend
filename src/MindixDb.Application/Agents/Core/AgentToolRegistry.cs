using Microsoft.Extensions.Logging;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Core;

public class AgentToolRegistry
{
    private readonly ILogger<AgentToolRegistry> _logger;
    private readonly Dictionary<string, IAgentTool> _tools = new(StringComparer.OrdinalIgnoreCase);

    public AgentToolRegistry(IEnumerable<IAgentTool> tools, ILogger<AgentToolRegistry> logger)
    {
        _logger = logger;

        foreach (var tool in tools)
            Register(tool);

        _logger.LogInformation("AgentToolRegistry initialized with {ToolCount} tool(s).", _tools.Count);
    }

    public void Register(IAgentTool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        _tools[tool.Name] = tool;
    }

    public IAgentTool Resolve(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Tool name is required.", nameof(name));

        if (!_tools.TryGetValue(name, out var tool))
            throw new KeyNotFoundException($"Tool '{name}' is not registered.");

        return tool;
    }

    public IReadOnlyCollection<IAgentTool> GetAll()
    {
        return _tools.Values.ToList().AsReadOnly();
    }

    public IReadOnlyCollection<AgentToolDescriptor> GetDescriptors(bool enabledOnly = true, AgentToolCategory? category = null)
    {
        var descriptors = _tools.Values
            .Select(tool => new AgentToolDescriptor
            {
                Name = tool.Name,
                DisplayName = tool.Name,
                Category = tool.Category,
                Description = tool.Description,
                InputDescription = tool.InputDescription,
                OutputDescription = tool.OutputDescription,
                InputSchemaJson = tool.InputSchemaJson,
                AllowedStepTypes = tool.AllowedStepTypes.Distinct().ToList(),
                Tags = tool.Tags.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                IsEnabled = tool.IsEnabled
            });

        if (enabledOnly)
            descriptors = descriptors.Where(descriptor => descriptor.IsEnabled);

        if (category.HasValue)
            descriptors = descriptors.Where(descriptor => descriptor.Category == category.Value);

        var catalog = descriptors.OrderBy(descriptor => descriptor.Name, StringComparer.OrdinalIgnoreCase).ToList();

        _logger.LogInformation(
            "Agent tool descriptor catalog built. EnabledOnly: {EnabledOnly}, CategoryFilter: {Category}, Count: {Count}",
            enabledOnly,
            category?.ToString() ?? "none",
            catalog.Count);

        return catalog;
    }
}
