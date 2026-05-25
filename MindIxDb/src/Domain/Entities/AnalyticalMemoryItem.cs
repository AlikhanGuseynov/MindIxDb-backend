namespace MindixDb.Domain.Entities;

public class AnalyticalMemoryItem
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Scope { get; set; } = "Project";
    public long ProjectId { get; set; }
    public long? DatabaseId { get; set; }
    public Guid? UserId { get; set; }
    public long? ChatId { get; set; }

    public string Category { get; set; } = default!;
    public string Key { get; set; } = default!;
    public string Content { get; set; } = default!;
    public string? ValueJson { get; set; }

    public string SourceType { get; set; } = "Agent";
    public string? SourceReference { get; set; }
    public string ValidationStatus { get; set; } = "Proposed";
    public string ConfidenceLevel { get; set; } = "Low";
    public double? ConfidenceScore { get; set; }

    public string? EvidenceIdsJson { get; set; }
    public string? TagsJson { get; set; }
    public string? RejectedReason { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastUsedAtUtc { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
    public Guid? CreatedByUserId { get; set; }
}

