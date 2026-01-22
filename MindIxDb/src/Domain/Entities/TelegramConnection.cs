public class TelegramConnection
{
    public long Id { get; set; }

    public long ProjectId { get; set; }
    public Project Project { get; set; } = null!;

    public string Name { get; set; } = default!;
    public string BotToken { get; set; } = default!;
    public string ChatId { get; set; } = default!;
    public bool IsConnected { get; set; }
    public long? IntegrationConnectionId { get; set; }
    public IntegrationConnection? IntegrationConnection { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
