using System.Text.Json;

namespace MindixDb.Application.DTOs;

public class MessagePartResDto
{
    public Guid Id { get; set; }
    public Guid MessageId { get; set; }
    public int Order { get; set; }
    public JsonElement PayloadJson { get; set; }
    public DateTime CreatedAt { get; set; }

    public string Type { get; set; } = default!;
    public JsonElement? MetadataJson { get; set; }
}
