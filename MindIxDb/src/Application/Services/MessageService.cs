using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MindixDb.Application.DTOs;
using MindixDb.Application.DTOs.Common;
using mindixdb.Infrastructure.DbContexts;

public class MessageService : IMessageService
{
    private readonly AppDbContext _db;

    public MessageService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<PagedResult<MessageResDto>> GetMessagesByChatIdAsync(
        long chatId, Guid userId, int page = 1, int limit = 20)
    {
        if (page < 1) page = 1;
        var offset = (page - 1) * limit;

        var chat = await _db.Chats
                       .AsNoTracking()
                       .FirstOrDefaultAsync(c => c.Id == chatId)
                   ?? throw new CustomException(ErrorCode.ChatNotFound);

        if (chat.AccessType == ChatAccessType.Private && chat.OwnerId != userId)
            throw new CustomException(ErrorCode.Forbidden);

        if (chat.AccessType == ChatAccessType.Shared)
        {
            var hasAccess = await _db.SharedChatAccesses
                .AnyAsync(x => x.ChatId == chatId && x.UserId == userId);

            if (!hasAccess && chat.OwnerId != userId)
                throw new CustomException(ErrorCode.Forbidden);
        }

        var total = await _db.Messages.CountAsync(m => m.ChatId == chatId);

        var messageEntities = await _db.Messages
            .AsNoTracking()
            .Where(m => m.ChatId == chatId)
            .Include(m => m.Steps)
            .Include(m => m.Parts)
            .OrderByDescending(m => m.CreatedAt)
            .Skip(offset)
            .Take(limit)
            .ToListAsync();

        var messages = messageEntities
            .Select(m => new MessageResDto
            {
                Id = m.Id,
                SenderId = m.SenderId,
                Question = m.Question ?? string.Empty,
                Answer = m.Answer,
                AiAnswer = m.AiAnswer,
                Query = m.Query,
                Explanation = m.Explanation,
                CreatedAt = m.CreatedAt,
                TableData = m.TableData,
                Status = m.Status,
                ErrorMessage = m.ErrorMessage,
                Steps = m.Steps
                    .Where(s => !string.Equals(s.Type, "Plan", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(s => s.StartedAt)
                    .ThenBy(s => s.Id)
                    .Select((s, index) => s.ToChatStepDto(index + 1))
                    .OrderBy(s => s.Order)
                    .ToList(),
                Parts = m.Parts
                    .OrderBy(p => p.Order)
                    .Select(p => new MessagePartResDto
                    {
                        Id = p.Id,
                        MessageId = p.MessageId,
                        Order = p.Order,
                        Type = p.Type,
                        PayloadJson = ParseJsonElement(p.PayloadJson),
                        CreatedAt = p.CreatedAt,
                        MetadataJson = ExtractPartMetadata(p.PayloadJson)
                    })
                    .ToList()
            })
            .ToList();

        return new PagedResult<MessageResDto>
        {
            Items = messages,
            Total = total,
            Page = page,
            Limit = limit
        };
    }

    public async Task<MessageResDto> CreateMessageAsync(long chatId, Guid userId, CreateMessageReqDto dto)
    {
        var chat = await _db.Chats.FirstOrDefaultAsync(c => c.Id == chatId)
                   ?? throw new CustomException(ErrorCode.ChatNotFound);

        if (chat.AccessType == ChatAccessType.Private && chat.OwnerId != userId)
            throw new CustomException(ErrorCode.Forbidden);

        if (chat.AccessType == ChatAccessType.Shared)
        {
            var hasAccess = await _db.SharedChatAccesses
                .AnyAsync(x => x.ChatId == chatId && x.UserId == userId);

            if (!hasAccess && chat.OwnerId != userId)
                throw new CustomException(ErrorCode.Forbidden);
        }

        var message = new Message
        {
            Id = Guid.NewGuid(),
            ChatId = chatId,
            SenderId = userId,
            Question = dto.Question,
            Answer = "Ответ будет позже...",
            CreatedAt = DateTime.UtcNow
        };

        _db.Messages.Add(message);
        await _db.SaveChangesAsync();

        return new MessageResDto
        {
            SenderId = message.SenderId,
            Question = message.Question,
            Answer = message.Answer,
            CreatedAt = message.CreatedAt
        };
    }

    private static JsonElement ParseJsonElement(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static JsonElement? ExtractPartMetadata(string payloadJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(payloadJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("stepId", out var stepId))
            {
                return null;
            }

            return JsonSerializer.SerializeToElement(new
            {
                stepId = stepId.ValueKind == JsonValueKind.String ? stepId.GetString() : stepId.ToString()
            });
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
