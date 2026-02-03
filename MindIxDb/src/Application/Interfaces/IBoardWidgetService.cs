using MindIxDb.Application.DTOs;

public interface IBoardWidgetService
{
    Task<List<BoardWidgetResDto>> GetUnplacedAsync(long organizationId, long boardId, Guid userId);
    Task<BoardWidgetResDto> CreateTextAsync(long organizationId, long boardId, CreateTextWidgetReqDto dto, Guid userId);
    Task<BoardWidgetResDto> SendFromMessageAsync(long organizationId, long boardId, SendFromMessageReqDto dto, Guid userId);
    Task<BoardWidgetResDto> PlaceAsync(long organizationId, long boardId, long widgetId, PlaceWidgetReqDto dto, Guid userId);
    Task UpdateLayoutBatchAsync(long organizationId, long boardId, UpdateLayoutBatchReqDto dto, Guid userId);
    Task UpdateLayoutBatchPublicAsync(string publicToken, UpdateLayoutBatchReqDto dto);
    Task<BoardWidgetResDto> UpdateTextAsync(long organizationId, long boardId, long widgetId, UpdateTextWidgetReqDto dto, Guid userId);
    Task<BoardWidgetResDto> UpdateTitleAsync(long organizationId, long boardId, long widgetId, UpdateWidgetTitleReqDto dto, Guid userId);
    Task DeleteAsync(long organizationId, long boardId, long widgetId, Guid userId);
}
