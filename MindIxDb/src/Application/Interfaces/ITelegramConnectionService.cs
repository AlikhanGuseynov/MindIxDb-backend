public interface ITelegramConnectionService
{
    Task<IReadOnlyList<TelegramConnectionResDto>> GetProjectConnectionsAsync(long projectId, Guid userId);
}
