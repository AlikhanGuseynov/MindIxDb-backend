public interface IChatService
{
    Task<Chat> CreateAsync(Guid userId, CreateChatReqDto dto);
}