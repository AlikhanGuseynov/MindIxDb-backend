using MindixDb.Application.DTOs.Common;

public interface IMessageService
{
    Task<PagedResult<MessageResDto>> GetMessagesByChatIdAsync(long chatId, Guid userId, int offset = 0, int limit = 20);
}