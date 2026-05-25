using MindIxDb.Application.Orchestration;

public interface IAnalyticalMemoryService
{
    Task<IReadOnlyList<AnalyticalMemoryContextItem>> GetRelevantMemoryAsync(
        AnalyticalMemoryQuery query,
        CancellationToken ct);

    Task<IReadOnlyList<AnalyticalMemoryWriteCandidate>> ProposeMemoryWritesAsync(
        AgentExecutionContext context,
        CancellationToken ct);

    Task<IReadOnlyList<AnalyticalMemoryContextItem>> CommitValidatedMemoryAsync(
        AgentExecutionContext context,
        CancellationToken ct);
}

public sealed record AnalyticalMemoryQuery(
    long ProjectId,
    long? DatabaseId,
    Guid? UserId,
    long? ChatId,
    string UserInput,
    IReadOnlyCollection<string> Categories,
    int Limit = 12);

public sealed record AnalyticalMemoryContextItem(
    Guid Id,
    string Scope,
    string Category,
    string Key,
    string Content,
    string? ValueJson,
    string SourceType,
    string? SourceReference,
    string ValidationStatus,
    string ConfidenceLevel,
    double? ConfidenceScore,
    DateTime CreatedAtUtc,
    DateTime? LastUsedAtUtc);

public sealed record AnalyticalMemoryWriteCandidate(
    string Category,
    string Key,
    string Content,
    string? ValueJson,
    string SourceType,
    string? SourceReference,
    string ValidationStatus,
    string ConfidenceLevel,
    double? ConfidenceScore,
    IReadOnlyCollection<string> EvidenceIds,
    IReadOnlyCollection<string> Tags,
    DateTime? ExpiresAtUtc);

public static class AnalyticalMemoryCategories
{
    public const string CanonicalMetric = "canonical_metric";
    public const string KnownJoin = "known_join";
    public const string BusinessEntity = "business_entity";
    public const string Caveat = "caveat";
    public const string ValidatedFinding = "validated_finding";
    public const string RejectedAssumption = "rejected_assumption";
    public const string UserPreference = "user_preference";

    public static readonly string[] PlanningDefaults =
    {
        CanonicalMetric,
        KnownJoin,
        BusinessEntity,
        Caveat,
        ValidatedFinding,
        RejectedAssumption,
        UserPreference
    };
}

public static class AnalyticalMemoryValidationStatuses
{
    public const string Proposed = "Proposed";
    public const string Validated = "Validated";
    public const string Rejected = "Rejected";
    public const string Expired = "Expired";
}
