using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using mindixdb.Infrastructure.DbContexts;
using MindIxDb.Application.Orchestration;
using MindIxDb.Domain.Entities;

public class StructuredContextService : IStructuredContextService
{
    private const int MaxActionHistory = 20;
    private const int MaxKeyFindings = 10;

    private readonly AppDbContext _db;
    private readonly IAiProviderFactory _aiFactory;
    private readonly IConfiguration _config;
    private readonly ILogger<StructuredContextService> _logger;
    private readonly Guid _botUserId;

    public StructuredContextService(
        AppDbContext db,
        IAiProviderFactory aiFactory,
        IConfiguration config,
        ILogger<StructuredContextService> logger)
    {
        _db = db;
        _aiFactory = aiFactory;
        _config = config;
        _logger = logger;
        _botUserId = Guid.Parse(config["System:BotUserId"]!);
    }

    public async Task<StructuredChatContext> GetOrCreateAsync(long chatId, CancellationToken ct)
    {
        var ctx = await _db.StructuredChatContexts
            .FirstOrDefaultAsync(c => c.ChatId == chatId, ct);

        if (ctx is not null) return ctx;

        // Try to migrate from legacy ChatSummary
        var legacy = await _db.ChatSummaries
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.ChatId == chatId, ct);

        ctx = new StructuredChatContext
        {
            ChatId = chatId,
            SummaryText = legacy?.SummaryText ?? string.Empty,
            UpToMessageCreatedAtUtc = legacy?.UpToMessageCreatedAtUtc,
            UpdatedAtUtc = DateTime.UtcNow
        };

        _db.StructuredChatContexts.Add(ctx);
        await _db.SaveChangesAsync(ct);

        _logger.LogDebug("Created StructuredChatContext for chat {ChatId}", chatId);
        return ctx;
    }

    public async Task UpdateAfterExecutionAsync(
        long chatId,
        StructuredIntent intent,
        OrchestrationContext orchestrationCtx,
        string? lastSql,
        CancellationToken ct)
    {
        var ctx = await GetOrCreateAsync(chatId, ct);

        _logger.LogDebug("Updating structured context for chat {ChatId}", chatId);

        // Update topic from intent
        if (!string.IsNullOrWhiteSpace(intent.Metric))
            ctx.CurrentTopic = intent.Metric;
        else if (!string.IsNullOrWhiteSpace(intent.Reasoning))
            ctx.CurrentTopic = TruncateText(intent.Reasoning, 500);

        // Update active filters from intent parameters
        if (intent.Parameters.Count > 0)
        {
            var existingFilters = DeserializeJson<Dictionary<string, object>>(ctx.ActiveFiltersJson) ?? new();
            foreach (var kv in intent.Parameters)
                existingFilters[kv.Key] = kv.Value;
            ctx.ActiveFiltersJson = JsonSerializer.Serialize(existingFilters);
        }

        if (!string.IsNullOrWhiteSpace(intent.TimePeriod))
        {
            var filters = DeserializeJson<Dictionary<string, object>>(ctx.ActiveFiltersJson) ?? new();
            filters["timePeriod"] = intent.TimePeriod;
            ctx.ActiveFiltersJson = JsonSerializer.Serialize(filters);
        }

        // Save last successful SQL
        if (!string.IsNullOrWhiteSpace(lastSql))
            ctx.LastSuccessfulSql = lastSql;

        // Append to action history
        var history = DeserializeJson<List<object>>(ctx.ActionHistoryJson) ?? new();
        history.Add(new
        {
            type = intent.Type,
            metric = intent.Metric,
            timestamp = DateTime.UtcNow,
            stepCount = orchestrationCtx.Results.Count,
            success = orchestrationCtx.Results.Values.All(r => r != null)
        });
        if (history.Count > MaxActionHistory)
            history = history.Skip(history.Count - MaxActionHistory).ToList();
        ctx.ActionHistoryJson = JsonSerializer.Serialize(history);

        // Update summary text via AI (condensed)
        await UpdateSummaryAsync(ctx, chatId, ct);

        // Generate suggestions for next questions
        await UpdateSuggestionsAsync(ctx, intent, orchestrationCtx, ct);

        ctx.UpdatedAtUtc = DateTime.UtcNow;
        _db.StructuredChatContexts.Update(ctx);
        await _db.SaveChangesAsync(ct);

        _logger.LogInformation("Structured context updated for chat {ChatId}, topic={Topic}",
            chatId, ctx.CurrentTopic);
    }

    private async Task UpdateSummaryAsync(StructuredChatContext ctx, long chatId, CancellationToken ct)
    {
        if (!_config.GetValue("Chat:SummaryEnabled", true))
            return;

        var summaryWindow = _config.GetValue("Chat:SummaryRecentWindow", 12);
        var summaryMaxChars = _config.GetValue("Chat:SummaryMaxChars", 900);

        var since = ctx.UpToMessageCreatedAtUtc ?? DateTime.MinValue;

        var messages = await _db.Messages
            .AsNoTracking()
            .Where(m => m.ChatId == chatId && m.CreatedAt > since)
            .Where(m =>
                (m.SenderId != _botUserId && !string.IsNullOrWhiteSpace(m.Question))
                || (m.SenderId == _botUserId && !string.IsNullOrWhiteSpace(m.Answer)
                    && m.Status == MessageStatus.Success))
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(ct);

        if (messages.Count == 0) return;

        if (summaryWindow > 0 && messages.Count > summaryWindow)
            messages = messages.Skip(messages.Count - summaryWindow).ToList();

        var lines = messages.Select(m =>
            m.SenderId == _botUserId
                ? $"Bot: {m.Answer}"
                : $"User: {m.Question}");

        var prompt = $$"""
            Ты обновляешь краткий контекст диалога для дальнейшего планирования ответа.
            Текущий контекст:
            "{{ctx.SummaryText}}"

            Новые сообщения (по порядку):
            {{string.Join("\n", lines)}}

            Обнови контекст одним абзацем. Максимум {{summaryMaxChars}} символов. Только факты, без воды.
            Верни только текст контекста без кавычек и маркировки.
            """;

        var provider = _aiFactory.GetProvider(AiModel.Gpt41Mini);
        var updated = await provider.GenerateAnswerAsync(prompt, ct);

        updated = updated.Trim();
        if (updated.Length > summaryMaxChars)
            updated = updated[..summaryMaxChars].TrimEnd() + "…";

        ctx.SummaryText = updated;
        ctx.UpToMessageCreatedAtUtc = messages.Last().CreatedAt;
    }

    private async Task UpdateSuggestionsAsync(
        StructuredChatContext ctx,
        StructuredIntent intent,
        OrchestrationContext orchestrationCtx,
        CancellationToken ct)
    {
        // Only generate suggestions if we had successful results
        if (!orchestrationCtx.Results.Values.Any(r => r != null))
            return;

        var resultSummary = orchestrationCtx.Results.Values
            .Where(r => r != null)
            .Select(r => new { r.Type, TextPreview = TruncateText(r.Text ?? "", 100) })
            .ToList();

        var prompt = $"""
            На основе выполненного запроса, предложи 2-3 следующих вопроса для анализа данных.
            Тип запроса: {intent.Type}
            Метрика: {intent.Metric ?? "не указана"}
            Результаты: {JsonSerializer.Serialize(resultSummary)}

            Верни JSON массив строк: ["вопрос 1", "вопрос 2", "вопрос 3"]
            Только JSON без текста.
            """;

        try
        {
            var provider = _aiFactory.GetProvider(AiModel.Gpt41Mini);
            var raw = await provider.GenerateAnswerAsync(prompt, ct);
            // Validate it's a JSON array
            var suggestions = JsonSerializer.Deserialize<List<string>>(raw);
            if (suggestions is { Count: > 0 })
                ctx.SuggestionsJson = JsonSerializer.Serialize(suggestions);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to generate suggestions for chat {ChatId}", ctx.ChatId);
        }
    }

    private static T? DeserializeJson<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<T>(json); }
        catch { return null; }
    }

    private static string TruncateText(string text, int maxLength)
        => text.Length <= maxLength ? text : text[..maxLength] + "…";
}
