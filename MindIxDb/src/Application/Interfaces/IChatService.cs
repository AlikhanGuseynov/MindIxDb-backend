public interface IChatService
{
    Task<string> CreateAsync(Guid userId, CreateChatReqDto dto);
    Task<ChatResDto> GetByIdAsync(long chatId, Guid userId);
    Task<List<ChatResDto>> GetByOrganizationForUserAsync(
        long organizationId,
        Guid userId,
        int page,
        int limit,
        long? projectId,
        long? databaseId);
    Task<List<UserChatListItemResDto>> GetAllForUserAsync(Guid userId, int page, int limit);
}
