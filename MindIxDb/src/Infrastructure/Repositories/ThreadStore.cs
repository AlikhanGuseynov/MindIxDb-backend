using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;
using MindixDb.Domain.Entities;
using MindIxDb.Application.Agent.Context;
using MindIxDb.Application.Agent.Protocol;
using MindIxDb.Application.Interfaces;

namespace MindIxDb.Infrastructure.Repositories;

/// <inheritdoc />
public sealed class ThreadStore : IThreadStore
{
    private readonly AppDbContext _db;

    public ThreadStore(AppDbContext db) => _db = db;

    public async Task<ConversationHistory> LoadAsync(long chatId, CancellationToken ct = default)
    {
        var rows = await _db.AgentThreadItems
            .AsNoTracking()
            .Where(row => row.ChatId == chatId)
            .OrderBy(row => row.Order)
            .ToListAsync(ct);

        return new ConversationHistory(rows.Select(ToThreadItem).OfType<ThreadItem>());
    }

    public async Task SaveAsync(
        long chatId,
        Guid messageId,
        ConversationHistory history,
        CancellationToken ct = default)
    {
        var existing = await _db.AgentThreadItems
            .Where(row => row.ChatId == chatId)
            .ToListAsync(ct);

        var existingById = existing.ToDictionary(row => row.Id, StringComparer.Ordinal);
        var currentIds = new HashSet<string>(StringComparer.Ordinal);

        for (var order = 0; order < history.Items.Count; order++)
        {
            var item = history.Items[order];
            currentIds.Add(item.Id);

            if (existingById.TryGetValue(item.Id, out var row))
            {
                // Компакция могла сдвинуть элемент — обновляем только позицию.
                row.Order = order;
                continue;
            }

            _db.AgentThreadItems.Add(ToEntity(item, chatId, messageId, order));
        }

        // То, что исчезло из истории, свёрнуто компакцией — в БД ему тоже не место,
        // иначе при следующей загрузке вернётся то, что модель уже не должна видеть.
        foreach (var row in existing.Where(row => !currentIds.Contains(row.Id)))
            _db.AgentThreadItems.Remove(row);

        await _db.SaveChangesAsync(ct);
    }

    private static AgentThreadItem ToEntity(ThreadItem item, long chatId, Guid messageId, int order)
    {
        var entity = new AgentThreadItem
        {
            Id = item.Id,
            ChatId = chatId,
            MessageId = messageId,
            Order = order,
            CreatedAtUtc = item.CreatedAtUtc
        };

        switch (item)
        {
            case UserMessageItem user:
                entity.Kind = AgentThreadItemKinds.User;
                entity.Content = user.Text;
                break;

            case AssistantMessageItem assistant:
                entity.Kind = AgentThreadItemKinds.Assistant;
                entity.Content = assistant.Text;
                break;

            case ToolCallItem call:
                entity.Kind = AgentThreadItemKinds.ToolCall;
                entity.CallId = call.CallId;
                entity.ToolName = call.ToolName;
                entity.Content = call.ArgumentsJson;
                break;

            case ToolResultItem result:
                entity.Kind = AgentThreadItemKinds.ToolResult;
                entity.CallId = result.CallId;
                entity.ToolName = result.ToolName;
                entity.Content = result.Content;
                entity.Success = result.Success;
                entity.Truncated = result.Truncated;
                break;

            case CompactionItem compaction:
                entity.Kind = AgentThreadItemKinds.Compaction;
                entity.Content = compaction.Summary;
                break;

            default:
                throw new InvalidOperationException($"Неизвестный тип элемента истории: {item.GetType().Name}");
        }

        return entity;
    }

    private static ThreadItem? ToThreadItem(AgentThreadItem row) => row.Kind switch
    {
        AgentThreadItemKinds.User =>
            new UserMessageItem(row.Content) { Id = row.Id, CreatedAtUtc = row.CreatedAtUtc },

        AgentThreadItemKinds.Assistant =>
            new AssistantMessageItem(row.Content) { Id = row.Id, CreatedAtUtc = row.CreatedAtUtc },

        AgentThreadItemKinds.ToolCall =>
            new ToolCallItem(row.CallId ?? row.Id, row.ToolName ?? string.Empty, row.Content)
            {
                Id = row.Id,
                CreatedAtUtc = row.CreatedAtUtc
            },

        AgentThreadItemKinds.ToolResult =>
            new ToolResultItem(
                row.CallId ?? row.Id,
                row.ToolName ?? string.Empty,
                row.Content,
                row.Success ?? true,
                row.Truncated)
            {
                Id = row.Id,
                CreatedAtUtc = row.CreatedAtUtc
            },

        AgentThreadItemKinds.Compaction =>
            new CompactionItem(row.Content) { Id = row.Id, CreatedAtUtc = row.CreatedAtUtc },

        // Неизвестный вид — пропускаем, а не роняем чат: строка могла остаться
        // от более новой версии схемы.
        _ => null
    };
}
