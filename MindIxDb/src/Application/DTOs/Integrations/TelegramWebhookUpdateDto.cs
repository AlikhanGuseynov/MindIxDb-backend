public class TelegramWebhookUpdateDto
{
    public TelegramMessageDto? Message { get; set; }

    public class TelegramMessageDto
    {
        public string? Text { get; set; }
        public TelegramChatDto? Chat { get; set; }
    }

    public class TelegramChatDto
    {
        public long Id { get; set; }
        public string? Username { get; set; }
        public string? Type { get; set; }
    }
}
