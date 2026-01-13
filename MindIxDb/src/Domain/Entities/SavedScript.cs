public class SavedScript
{
    public long Id { get; set; }

    public Guid OwnerUserId { get; set; }
    public User OwnerUser { get; set; } = null!;

    public long ProjectId { get; set; }
    public Project Project { get; set; } = null!;

    public long DatabaseId { get; set; }
    public Database Database { get; set; } = null!;

    public string SqlText { get; set; } = default!;
    public string Name { get; set; } = default!;
    public string? Description { get; set; }
    public SavedScriptVisibility Visibility { get; set; } = SavedScriptVisibility.Private;

    public string? Tags { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastExecutedAt { get; set; }

    public List<SavedScriptShare> SharedUsers { get; set; } = new();
    public List<SavedScriptResult> Results { get; set; } = new();
}
