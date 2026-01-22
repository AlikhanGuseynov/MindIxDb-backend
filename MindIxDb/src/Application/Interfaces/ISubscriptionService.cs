using MindixDb.Application.DTOs.Common;

public interface ISubscriptionService
{
    Task<List<SubscriptionResDto>> GetListAsync(long projectId, Guid userId);
    Task<SubscriptionResDto> GetByIdAsync(long projectId, long id, Guid userId);
    Task<SubscriptionResDto> CreateAsync(long projectId, Guid userId, CreateSubscriptionReqDto dto);
    Task<SubscriptionSafeResDto> CreateFromMessageAsync(long projectId, Guid userId, CreateSubscriptionFromMessageReqDto dto);
    Task<SubscriptionResDto> UpdateAsync(long projectId, long id, Guid userId, UpdateSubscriptionReqDto dto);
    Task EnableAsync(long projectId, long id, Guid userId);
    Task DisableAsync(long projectId, long id, Guid userId);
    Task DeleteAsync(long projectId, long id, Guid userId);
    Task<SubscriptionRunResDto> RunNowAsync(long projectId, long id, Guid userId, bool isTest = false);
    Task<PagedResult<SubscriptionRunResDto>> GetRunsAsync(long projectId, long id, Guid userId, int page, int limit);
}
