using MindixDb.Application.DTOs;

public class MessageResDto
{
    public Guid Id { get; set; }
    public Guid? SenderId { get; set; }
    public string Question { get; set; } = string.Empty;
    public string? Answer { get; set; }
    public string? AiAnswer { get; set; }
    public string? Query { get; set; }
    public string? Explanation { get; set; }
    public string? TableData { get; set; }
    public DateTime CreatedAt { get; set; }
    public MessageStatus Status { get; set; }
    public string? ErrorMessage { get; set; }
    public List<ChatMessageStepDto> Steps { get; set; } = new();
    public List<MessagePartResDto> Parts { get; set; } = new();
}
