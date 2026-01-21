namespace MindIxDb.Application.DTOs;

public class SendFromMessageReqDto
{
    public Guid MessageId { get; set; }
    public string ResultKind { get; set; } = default!;
    public string? Title { get; set; }
}
