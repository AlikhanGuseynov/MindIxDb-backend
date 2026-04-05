namespace MindixDb.Application.DTOs;

public class MessagePartResDto
{
    public Guid Id { get; set; }
    public Guid MessageId { get; set; }
    public int Order { get; set; }
    public string PayloadJson { get; set; } = default!;
    public DateTime CreatedAt { get; set; }

    public string Type { get; set; }
    public string? MetadataJson { get; set; }
}
