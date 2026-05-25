using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using mindixdb.Infrastructure.DbContexts;
using MindixDb.Domain.Entities;
using MindIxDb.Application.Orchestration;

public sealed class AnalyticalMemoryService : IAnalyticalMemoryService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly AppDbContext _db;
    private readonly AgentRuntimeOptions _options;

    public AnalyticalMemoryService(AppDbContext db, IOptions<AgentRuntimeOptions> options)
    {
        _db = db;
        _options = options.Value;
    }

    public async Task<IReadOnlyList<AnalyticalMemoryContextItem>> GetRelevantMemoryAsync(
        AnalyticalMemoryQuery query,
        CancellationToken ct)
    {
        var limit = Math.Clamp(query.Limit, 1, 30);
        var now = DateTime.UtcNow;
        var categories = NormalizeCategories(query.Categories);
        var tokens = Tokenize(query.UserInput);

        if (!_options.EnableAnalyticalMemory)
            return Array.Empty<AnalyticalMemoryContextItem>();

        List<AnalyticalMemoryItem> candidates;
        try
        {
            candidates = await _db.AnalyticalMemoryItems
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
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Array.Empty<AnalyticalMemoryContextItem>();
        }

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
        if (!_options.EnableAnalyticalMemory)
            return Task.FromResult<IReadOnlyList<AnalyticalMemoryWriteCandidate>>(
                Array.Empty<AnalyticalMemoryWriteCandidate>());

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

        var stepTypeById = (context.Plan?.Steps ?? new List<AgentExecutionStep>())
            .ToDictionary(step => step.Id, step => step.Type, StringComparer.OrdinalIgnoreCase);

        foreach (var observation in context.Results.Values)
        {
            stepTypeById.TryGetValue(observation.StepId, out var stepType);
            if (!IsValidatedObservation(observation, stepType))
                continue;

            foreach (var finding in observation.Findings)
            {
                if (string.IsNullOrWhiteSpace(finding))
                    continue;

                candidates.Add(new AnalyticalMemoryWriteCandidate(
                    AnalyticalMemoryCategories.ValidatedFinding,
                    BuildKey(finding),
                    finding.Trim(),
                    Serialize(new
                    {
                        observation.StepId,
                        StepType = stepType,
                        observation.Text,
                        observation.Hypothesis,
                        observation.HypothesisStatus,
                        observation.ConfidenceScore,
                        observation.InformationGain
                    }),
                    "AgentStepObservation",
                    observation.ObservationId,
                    AnalyticalMemoryValidationStatuses.Validated,
                    ConfidenceLevels.High,
                    observation.ConfidenceScore,
                    observation.Evidence,
                    new[] { "validated_finding", stepType ?? "unknown_step" },
                    DateTime.UtcNow.AddMonths(6)));
            }
        }

        return Task.FromResult<IReadOnlyList<AnalyticalMemoryWriteCandidate>>(candidates);
    }

    public async Task<IReadOnlyList<AnalyticalMemoryContextItem>> CommitValidatedMemoryAsync(
        AgentExecutionContext context,
        CancellationToken ct)
    {
        if (!_options.EnableAnalyticalMemory)
            return Array.Empty<AnalyticalMemoryContextItem>();

        var candidates = await ProposeMemoryWritesAsync(context, ct);
        var eligibleCandidates = candidates
            .Where(IsAutoStorableCandidate)
            .GroupBy(candidate => $"{candidate.Category}\u001f{candidate.Key}", StringComparer.OrdinalIgnoreCase)
            .Select(group => group
                .OrderByDescending(candidate => candidate.ConfidenceScore ?? 0)
                .First())
            .ToList();

        if (eligibleCandidates.Count == 0)
            return Array.Empty<AnalyticalMemoryContextItem>();

        var stored = new List<AnalyticalMemoryItem>();
        var now = DateTime.UtcNow;

        try
        {
            foreach (var candidate in eligibleCandidates)
            {
                var existing = await _db.AnalyticalMemoryItems
                    .FirstOrDefaultAsync(item =>
                        item.ProjectId == context.ProjectId &&
                        item.DatabaseId == context.DatabaseId &&
                        item.Category == candidate.Category &&
                        item.Key == candidate.Key,
                        ct);

                if (existing is null)
                {
                    existing = new AnalyticalMemoryItem
                    {
                        ProjectId = context.ProjectId,
                        DatabaseId = context.DatabaseId,
                        UserId = context.UserId,
                        ChatId = context.ChatId,
                        Scope = "ProjectDatabase",
                        Category = candidate.Category,
                        Key = candidate.Key,
                        CreatedAtUtc = now,
                        CreatedByUserId = context.UserId
                    };

                    _db.AnalyticalMemoryItems.Add(existing);
                }

                existing.Content = candidate.Content;
                existing.ValueJson = candidate.ValueJson;
                existing.SourceType = candidate.SourceType;
                existing.SourceReference = candidate.SourceReference;
                existing.ValidationStatus = candidate.ValidationStatus;
                existing.ConfidenceLevel = candidate.ConfidenceLevel;
                existing.ConfidenceScore = candidate.ConfidenceScore;
                existing.EvidenceIdsJson = Serialize(candidate.EvidenceIds);
                existing.TagsJson = Serialize(candidate.Tags);
                existing.UpdatedAtUtc = now;
                existing.LastUsedAtUtc = now;
                existing.ExpiresAtUtc = candidate.ExpiresAtUtc;

                stored.Add(existing);
            }

            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Array.Empty<AnalyticalMemoryContextItem>();
        }

        return stored.Select(ToContextItem).ToList();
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

    private static bool IsValidatedObservation(AgentStepObservation observation, string? stepType)
    {
        if (!string.Equals(observation.Outcome, "Success", StringComparison.OrdinalIgnoreCase))
            return false;

        if (observation.Findings.Count == 0 || observation.Evidence.Count == 0)
            return false;

        if (observation.Contradictions.Count > 0 || observation.ContradictionRisk.GetValueOrDefault() > 0.2)
            return false;

        if (observation.ConfidenceScore.GetValueOrDefault() < 0.7)
            return false;

        return string.Equals(stepType, "ValidateFinding", StringComparison.OrdinalIgnoreCase) ||
               observation.AnswerReady;
    }

    private static bool IsAutoStorableCandidate(AnalyticalMemoryWriteCandidate candidate)
    {
        var isAllowedCategory =
            string.Equals(candidate.Category, AnalyticalMemoryCategories.ValidatedFinding, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(candidate.Category, AnalyticalMemoryCategories.UserPreference, StringComparison.OrdinalIgnoreCase);

        return isAllowedCategory &&
               string.Equals(candidate.ValidationStatus, AnalyticalMemoryValidationStatuses.Validated, StringComparison.OrdinalIgnoreCase) &&
               !string.IsNullOrWhiteSpace(candidate.Key) &&
               !string.IsNullOrWhiteSpace(candidate.Content);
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
