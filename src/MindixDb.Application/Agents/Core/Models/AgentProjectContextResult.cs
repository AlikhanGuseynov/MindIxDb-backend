namespace MindixDb.Application.Agents.Core.Models;

public class AgentProjectContextResult
{
    public long ChatId { get; set; }
    public long? ProjectId { get; set; }
    public long? DatabaseId { get; set; }
    public string? ChatName { get; set; }
    public string? DatabaseType { get; set; }
    public List<AgentTableInfo> AvailableTables { get; set; } = new();
    public List<AgentColumnInfo> AvailableColumns { get; set; } = new();
    public List<string> Errors { get; set; } = new();
}
