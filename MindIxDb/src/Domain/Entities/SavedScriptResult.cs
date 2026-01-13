public class SavedScriptResult
{
    public Guid Id { get; set; }

    public long SavedScriptId { get; set; }
    public SavedScript SavedScript { get; set; } = null!;

    public long ProjectId { get; set; }
    public long DatabaseId { get; set; }

    public string ColumnsJson { get; set; } = default!;
    public string RowsJson { get; set; } = default!;

    public int RowCount { get; set; }
    public bool Truncated { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiresAt { get; set; }
}
