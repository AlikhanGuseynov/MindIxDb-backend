using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;

public class MessageService : IMessageService
{
    private readonly AppDbContext _db;

    public MessageService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<List<MessageResDto>> GetMessagesByChatIdAsync(long chatId, Guid userId)
    {
        var chat = await _db.Chats
                       .AsNoTracking()
                       .FirstOrDefaultAsync(c => c.Id == chatId)
                   ?? throw new CustomException(ErrorCode.ChatNotFound);

        var isOwner = chat.OwnerId == userId;

        if (chat.AccessType == ChatAccessType.Private && !isOwner)
            throw new CustomException(ErrorCode.Forbidden);

        if (chat.AccessType == ChatAccessType.Shared && !isOwner)
        {
            var hasAccess = await _db.SharedChatAccesses
                .AnyAsync(x => x.ChatId == chatId && x.UserId == userId);

            if (!hasAccess)
                throw new CustomException(ErrorCode.Forbidden);
        }

        return await _db.Messages
            .AsNoTracking()
            .Where(m => m.ChatId == chatId)
            .OrderBy(m => m.CreatedAt)
            .Select(m => new MessageResDto
            {
                Id = m.Id,
                SenderId = m.SenderId,
                Question = m.Question,
                Answer = m.Answer,
                CreatedAt = m.CreatedAt
            })
            .ToListAsync();
    }
}