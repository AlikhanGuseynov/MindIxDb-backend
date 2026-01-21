public interface IChatService
{
    Task<string> CreateAsync(Guid userId, CreateChatReqDto dto);
    Task<ChatResDto> GetByIdAsync(long chatId, Guid userId);
}
