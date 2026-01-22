public class TelegramConnectionResDto
{
    public string Id { get; set; } = null!;
    public string ChatId { get; set; } = null!;
    public bool IsConnected { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
