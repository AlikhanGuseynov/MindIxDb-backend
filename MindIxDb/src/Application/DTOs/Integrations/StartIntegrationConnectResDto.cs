public class StartIntegrationConnectResDto
{
    public string SessionId { get; set; } = default!;
    public string Code { get; set; } = default!;
    public DateTime ExpiresAt { get; set; }
    public string? BotUsername { get; set; }
}
