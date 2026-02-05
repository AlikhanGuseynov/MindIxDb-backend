namespace MindixDb.Domain.Agents;

public sealed class AskUserQuestion
{
    public string QuestionId { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string RelatedStepId { get; set; } = string.Empty;
    public List<string>? Options { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
