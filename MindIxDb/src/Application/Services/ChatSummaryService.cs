using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using mindixdb.Infrastructure.DbContexts;
using MindIxDb.Application.Orchestration;
using MindIxDb.Domain.Entities;

public class ChatSummaryService : IChatSummaryService
{
    private readonly IAiProviderFactory _aiFactory;
    private readonly IConfiguration _config;
    private readonly AppDbContext _db;
    private readonly Guid _botUserId;

    public ChatSummaryService(AppDbContext db, IAiProviderFactory aiFactory, IConfiguration config)
    {
        _db = db;
        _aiFactory = aiFactory;
        _config = config;
        _botUserId = Guid.Parse(config["System:BotUserId"]!);
    }

    public async Task<string> GetSummaryAsync(long chatId, CancellationToken ct)
    {
        var summary = await _db.ChatSummaries
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.ChatId == chatId, ct);

        if (summary != null)
        {
            return summary.SummaryText;
        }

        var empty = new ChatSummary
        {
            ChatId = chatId,
            SummaryText = string.Empty,
            UpdatedAtUtc = DateTime.UtcNow
        };

        _db.ChatSummaries.Add(empty);
        await _db.SaveChangesAsync(ct);

        return empty.SummaryText;
    }

    public async Task<string> EnsureUpToDateAsync(long chatId, int recentWindow, CancellationToken ct)
    {
        var summary = await _db.ChatSummaries
            .FirstOrDefaultAsync(s => s.ChatId == chatId, ct);

        if (summary is null)
        {
            summary = new ChatSummary
            {
                ChatId = chatId,
                SummaryText = string.Empty,
                UpdatedAtUtc = DateTime.UtcNow
            };

            _db.ChatSummaries.Add(summary);
            await _db.SaveChangesAsync(ct);
        }

        if (!_config.GetValue("Chat:SummaryEnabled", true))
        {
            return summary.SummaryText;
        }

        var since = summary.UpToMessageCreatedAtUtc ?? DateTime.MinValue;

        var messages = await _db.Messages
            .AsNoTracking()
            .Where(m => m.ChatId == chatId && m.CreatedAt > since)
            .Where(m =>
                (m.SenderId != _botUserId && !string.IsNullOrWhiteSpace(m.Question))
                || (m.SenderId == _botUserId && !string.IsNullOrWhiteSpace(m.Answer)
                    && m.Status == MessageStatus.Success))
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(ct);

        if (messages.Count == 0)
        {
            return summary.SummaryText;
        }

        if (recentWindow > 0 && messages.Count > recentWindow)
        {
            messages = messages.Skip(messages.Count - recentWindow).ToList();
        }

        var summaryMaxChars = _config.GetValue("Chat:SummaryMaxChars", 900);

        var lines = messages.Select(m =>
            m.SenderId == _botUserId
                ? $"Bot: {m.Answer}"
                : $"User: {m.Question}");

        var prompt = $$"""
                      Ты обновляешь краткий контекст диалога для дальнейшего планирования ответа.
                      Текущий контекст:
                      "{{summary.SummaryText}}"

                      Новые сообщения (по порядку):
                      {{string.Join("\n", lines)}}

                      Обнови контекст одним абзацем. Максимум {{summaryMaxChars}} символов. Только факты, без воды.
                      Верни только текст контекста без кавычек и маркировки.
                      """;

        var provider = _aiFactory.GetProvider(AiModel.Gpt41Mini);
        var updated = await provider.GenerateAnswerAsync(prompt, ct);

        updated = updated.Trim();
        if (updated.Length > summaryMaxChars)
        {
            updated = updated[..summaryMaxChars].TrimEnd() + "…";
        }

        summary.SummaryText = updated;
        summary.UpToMessageCreatedAtUtc = messages.Last().CreatedAt;
        summary.UpdatedAtUtc = DateTime.UtcNow;

        _db.ChatSummaries.Update(summary);
        await _db.SaveChangesAsync(ct);

        return summary.SummaryText;
    }

    public async Task<string?> GetStructuredSessionContextAsync(long chatId, CancellationToken ct)
    {
        // Берём план последнего успешного ответа бота в чате (он персистится в Message.AiAnswer).
        var lastPlanJson = await _db.Messages
            .AsNoTracking()
            .Where(m => m.ChatId == chatId
                        && m.SenderId == _botUserId
                        && m.Status == MessageStatus.Success
                        && m.AiAnswer != null)
            .OrderByDescending(m => m.CreatedAt)
            .Select(m => m.AiAnswer)
            .FirstOrDefaultAsync(ct);

        if (string.IsNullOrWhiteSpace(lastPlanJson))
            return null;

        List<AgentExecutionPlan>? plans;
        try
        {
            plans = JsonSerializer.Deserialize<List<AgentExecutionPlan>>(lastPlanJson);
        }
        catch
        {
            return null;
        }

        var plan = plans?.LastOrDefault();
        if (plan is null)
            return null;

        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(plan.BusinessQuestion))
            lines.Add($"Прошлый бизнес-вопрос: {plan.BusinessQuestion}");
        if (!string.IsNullOrWhiteSpace(plan.MetricDefinition))
            lines.Add($"Установленная метрика: {plan.MetricDefinition}");
        if (!string.IsNullOrWhiteSpace(plan.InvestigationGoal))
            lines.Add($"Цель прошлого анализа: {plan.InvestigationGoal}");

        return lines.Count == 0 ? null : string.Join("\n", lines);
    }
}
