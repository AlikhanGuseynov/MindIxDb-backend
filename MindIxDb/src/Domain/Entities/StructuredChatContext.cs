namespace MindIxDb.Domain.Entities;

public class StructuredChatContext
{
    public long ChatId { get; set; }
    public Chat Chat { get; set; } = null!;

    /// <summary>Current topic of conversation (e.g., "revenue analysis", "user retention").</summary>
    public string? CurrentTopic { get; set; }

    /// <summary>Active filters as JSON (e.g., {"period":"2024-Q1","region":"US"}).</summary>
    public string? ActiveFiltersJson { get; set; }

    /// <summary>Last successfully executed SQL query (for modification/follow-up).</summary>
    public string? LastSuccessfulSql { get; set; }

    /// <summary>Key findings from the conversation as JSON array.</summary>
    public string? KeyFindingsJson { get; set; }

    /// <summary>Suggested follow-up questions as JSON array.</summary>
    public string? SuggestionsJson { get; set; }

    /// <summary>Action history metadata as JSON array (last N actions).</summary>
    public string? ActionHistoryJson { get; set; }

    /// <summary>Legacy summary text (migrated from ChatSummary).</summary>
    public string SummaryText { get; set; } = string.Empty;

    public DateTime? UpToMessageCreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
