namespace MindixDb.Application.Agents.Core.Models;

public class AgentColumnInfo
{
    public long Id { get; set; }
    public long TableId { get; set; }
    public string TableName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? DisplayName { get; set; }
    public string? Type { get; set; }
}
