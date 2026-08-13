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
