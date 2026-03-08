using MindixDb.Application.Agents.Core;
using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Abstractions;

public interface IAgentToolDescriptorProvider
{
    IReadOnlyCollection<AgentToolDescriptor> GetDescriptors(bool enabledOnly = true, AgentToolCategory? category = null);
}
