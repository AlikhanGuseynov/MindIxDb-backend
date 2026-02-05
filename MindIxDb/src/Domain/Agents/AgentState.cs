using System.Text.Json.Serialization;

namespace MindixDb.Domain.Agents;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AgentState
{
    Running,
    WaitingForUser,
    Resumed,
    Completed
}
