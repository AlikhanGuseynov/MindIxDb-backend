public interface IChatService
{
    Task<string> CreateAsync(Guid userId, CreateChatReqDto dto);
}