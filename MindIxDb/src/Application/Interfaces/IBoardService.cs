using MindIxDb.Application.DTOs;

public interface IBoardService
{
    Task<BoardResDto> CreateAsync(long organizationId, CreateBoardReqDto dto, Guid userId);
    Task<List<BoardResDto>> GetListAsync(long organizationId, Guid userId, string? query);
    Task<BoardDetailsResDto> GetByIdAsync(long organizationId, long boardId, Guid userId);
    Task<BoardResDto> UpdateAsync(long organizationId, long boardId, UpdateBoardReqDto dto, Guid userId);
    Task DeleteAsync(long organizationId, long boardId, Guid userId);
    Task<BoardResDto> UpdatePublicAsync(long organizationId, long boardId, UpdateBoardPublicReqDto dto, Guid userId);
    Task<BoardDetailsResDto> GetPublicByTokenAsync(string token);
}
