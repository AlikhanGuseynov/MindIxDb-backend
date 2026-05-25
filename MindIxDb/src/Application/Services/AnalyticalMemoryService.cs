using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;
using MindixDb.Domain.Entities;
using MindIxDb.Application.Orchestration;

public sealed class AnalyticalMemoryService : IAnalyticalMemoryService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly AppDbContext _db;

    public AnalyticalMemoryService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<AnalyticalMemoryContextItem>> GetRelevantMemoryAsync(
        AnalyticalMemoryQuery query,
        CancellationToken ct)
    {
        var limit = Math.Clamp(query.Limit, 1, 30);
        var now = DateTime.UtcNow;
        var categories = NormalizeCategories(query.Categories);
        var tokens = Tokenize(query.UserInput);

        var candidates = await _db.AnalyticalMemoryItems
            .AsNoTracking()
            .Where(item => item.ProjectId == query.ProjectId)
            .Where(item => item.DatabaseId == null || item.DatabaseId == query.DatabaseId)
            .Where(item => item.ExpiresAtUtc == null || item.ExpiresAtUtc > now)
            .Where(item => item.ValidationStatus != AnalyticalMemoryValidationStatuses.Rejected)
            .Where(item => item.ValidationStatus != AnalyticalMemoryValidationStatuses.Expired)
            .Where(item => categories.Count == 0 || categories.Contains(item.Category))
            .OrderByDescending(item => item.DatabaseId == query.DatabaseId)
            .ThenByDescending(item => item.UserId == query.UserId)
            .ThenByDescending(item => item.ChatId == query.ChatId)
            .ThenByDescending(item => item.ValidationStatus == AnalyticalMemoryValidationStatuses.Validated)
            .ThenByDescending(item => item.ConfidenceScore ?? 0)
            .ThenByDescending(item => item.LastUsedAtUtc ?? item.CreatedAtUtc)
            .Take(Math.Max(limit * 4, limit))
            .ToListAsync(ct);

        return candidates
            .Select(item => new
            {
                Item = item,
                Score = ScoreRelevance(item, tokens, query)
            })
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Item.ConfidenceScore ?? 0)
            .Take(limit)
            .Select(x => ToContextItem(x.Item))
            .ToList();
    }

    public Task<IReadOnlyList<AnalyticalMemoryWriteCandidate>> ProposeMemoryWritesAsync(
        AgentExecutionContext context,
        CancellationToken ct)
    {
        var candidates = new List<AnalyticalMemoryWriteCandidate>();

        foreach (var metric in context.Investigation.MetricDefinitions)
        {
            if (string.IsNullOrWhiteSpace(metric.Name) || string.IsNullOrWhiteSpace(metric.Formula))
                continue;

            candidates.Add(new AnalyticalMemoryWriteCandidate(
                AnalyticalMemoryCategories.CanonicalMetric,
                metric.Name.Trim(),
                metric.Formula.Trim(),
                Serialize(new
                {
                    metric.Grain,
                    metric.Timeframe,
                    metric.Baseline,
                    metric.Filters,
                    metric.RequiredFields
                }),
                "AgentInvestigation",
                context.MessageId.ToString("N"),
                AnalyticalMemoryValidationStatuses.Proposed,
                ConfidenceLevels.Medium,
                0.6,
                Array.Empty<string>(),
                new[] { "metric_definition" },
                null));
        }

        foreach (var finding in context.Investigation.Findings.Where(f => f.Validated))
        {
            if (string.IsNullOrWhiteSpace(finding.Statement))
                continue;

            candidates.Add(new AnalyticalMemoryWriteCandidate(
                AnalyticalMemoryCategories.ValidatedFinding,
                BuildKey(finding.Statement),
                finding.Statement.Trim(),
                Serialize(new
                {
                    finding.CaveatIds,
                    finding.Confidence.Reason,
                    finding.Confidence.ReasonCodes
                }),
                "AgentInvestigation",
                context.MessageId.ToString("N"),
                AnalyticalMemoryValidationStatuses.Validated,
                finding.Confidence.Level,
                finding.Confidence.Score,
                finding.EvidenceIds,
                new[] { "validated_finding" },
                DateTime.UtcNow.AddMonths(6)));
        }

        foreach (var assumption in context.Investigation.Assumptions)
        {
            if (!assumption.RequiresUserConfirmation || string.IsNullOrWhiteSpace(assumption.Statement))
                continue;

            candidates.Add(new AnalyticalMemoryWriteCandidate(
                AnalyticalMemoryCategories.Caveat,
                BuildKey(assumption.Statement),
                assumption.Statement.Trim(),
                Serialize(new
                {
                    assumption.Impact,
                    assumption.Source
                }),
                "AgentInvestigation",
                context.MessageId.ToString("N"),
                AnalyticalMemoryValidationStatuses.Proposed,
                ConfidenceLevels.Low,
                0.3,
                Array.Empty<string>(),
                new[] { "assumption", "needs_confirmation" },
                DateTime.UtcNow.AddMonths(3)));
        }

        return Task.FromResult<IReadOnlyList<AnalyticalMemoryWriteCandidate>>(candidates);
    }

    private static HashSet<string> NormalizeCategories(IReadOnlyCollection<string>? categories)
    {
        return (categories ?? Array.Empty<string>())
            .Where(category => !string.IsNullOrWhiteSpace(category))
            .Select(category => category.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static HashSet<string> Tokenize(string? text)
    {
        return (text ?? string.Empty)
            .Split(new[] { ' ', '\t', '\r', '\n', ',', '.', ':', ';', '!', '?', '/', '\\', '-', '_', '(', ')' },
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(token => token.Length >= 3)
            .Select(token => token.ToLowerInvariant())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static double ScoreRelevance(
        AnalyticalMemoryItem item,
        IReadOnlySet<string> tokens,
        AnalyticalMemoryQuery query)
    {
        var score = 0.0;

        if (item.DatabaseId == query.DatabaseId) score += 3;
        if (item.UserId == query.UserId) score += 2;
        if (item.ChatId == query.ChatId) score += 2;
        if (item.ValidationStatus == AnalyticalMemoryValidationStatuses.Validated) score += 2;
        score += item.ConfidenceScore ?? 0;

        if (tokens.Count == 0)
            return score;

        var searchable = $"{item.Key} {item.Content} {item.TagsJson}".ToLowerInvariant();
        score += tokens.Count(token => searchable.Contains(token, StringComparison.OrdinalIgnoreCase)) * 1.5;

        return score;
    }

    private static AnalyticalMemoryContextItem ToContextItem(AnalyticalMemoryItem item)
    {
        return new AnalyticalMemoryContextItem(
            item.Id,
            item.Scope,
            item.Category,
            item.Key,
            item.Content,
            item.ValueJson,
            item.SourceType,
            item.SourceReference,
            item.ValidationStatus,
            item.ConfidenceLevel,
            item.ConfidenceScore,
            item.CreatedAtUtc,
            item.LastUsedAtUtc);
    }

    private static string BuildKey(string value)
    {
        var normalized = value.Trim();
        return normalized.Length <= 120 ? normalized : normalized[..120].TrimEnd();
    }

    private static string Serialize<T>(T value)
    {
        return JsonSerializer.Serialize(value, JsonOptions);
    }
}
