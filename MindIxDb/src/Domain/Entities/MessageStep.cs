namespace MindixDb.Domain.Entities;

public class MessageStep
{
    public Guid Id { get; set; }
    public Guid MessageId { get; set; }
    public string StepId { get; set; } = default!;
    public string Type { get; set; } = default!;
    public string? ArgsJson { get; set; }
    public string? OutputJson { get; set; }
    public string Status { get; set; } = "Pending"; // Pending|Running|Success|Failed
    public DateTime StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string? Error { get; set; }

    public Message? Message { get; set; }
}