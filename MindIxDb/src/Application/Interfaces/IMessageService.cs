public interface IMessageService
{
    Task<List<MessageResDto>> GetMessagesByChatIdAsync(long chatId, Guid userId);
}