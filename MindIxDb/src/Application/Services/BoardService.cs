using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;
using MindIxDb.Application.DTOs;

public class BoardService : IBoardService
{
    private const int NameMaxLength = 200;
    private const int DescriptionMaxLength = 1000;

    private readonly IAccessGuard _accessGuard;
    private readonly AppDbContext _db;
    private readonly IHashIdEncoder _hash;

    public BoardService(AppDbContext db, IAccessGuard accessGuard, IHashIdEncoder hash)
    {
        _db = db;
        _accessGuard = accessGuard;
        _hash = hash;
    }

    public async Task<BoardResDto> CreateAsync(long organizationId, CreateBoardReqDto dto, Guid userId)
    {
        await _accessGuard.EnsureOrganizationAccess(organizationId, userId);
        ValidateName(dto.Name, dto.Description);

        var now = DateTime.UtcNow;
        var board = new Board
        {
            OrganizationId = organizationId,
            Name = dto.Name.Trim(),
            Description = NormalizeDescription(dto.Description),
            CreatedByUserId = userId,
            CreatedAt = now,
            UpdatedAt = now,
            IsPublic = false,
            PublicToken = null
        };

        _db.Boards.Add(board);
        await _db.SaveChangesAsync();

        return ToResDto(board, includeToken: false);
    }

    public async Task<List<BoardResDto>> GetListAsync(long organizationId, Guid userId, string? query)
    {
        await _accessGuard.EnsureOrganizationAccess(organizationId, userId);

        var boardsQuery = _db.Boards
            .AsNoTracking()
            .Where(b => b.OrganizationId == organizationId);

        if (!string.IsNullOrWhiteSpace(query))
            boardsQuery = boardsQuery.Where(b => b.Name.ToLower().Contains(query.Trim().ToLower()));

        var boards = await boardsQuery
            .OrderByDescending(b => b.UpdatedAt)
            .ToListAsync();

        return boards.Select(b => ToResDto(b, includeToken: true)).ToList();
    }

    public async Task<BoardDetailsResDto> GetByIdAsync(long organizationId, long boardId, Guid userId)
    {
        await _accessGuard.EnsureOrganizationAccess(organizationId, userId);

        var board = await _db.Boards
            .AsNoTracking()
            .Include(b => b.Widgets)
            .FirstOrDefaultAsync(b => b.Id == boardId);

        if (board == null || board.OrganizationId != organizationId)
            throw new CustomException(ErrorCode.BoardNotFound);

        return ToDetailsDto(board, includeToken: true, placedOnly: true);
    }

    public async Task<BoardResDto> UpdateAsync(long organizationId, long boardId, UpdateBoardReqDto dto, Guid userId)
    {
        await _accessGuard.EnsureOrganizationAccess(organizationId, userId);

        var board = await _db.Boards.FirstOrDefaultAsync(b => b.Id == boardId);
        if (board == null || board.OrganizationId != organizationId)
            throw new CustomException(ErrorCode.BoardNotFound);

        if (dto.Name != null)
        {
            ValidateName(dto.Name, dto.Description ?? board.Description);
            board.Name = dto.Name.Trim();
        }

        if (dto.Description != null)
        {
            if (dto.Description.Length > DescriptionMaxLength)
                throw new CustomException(ErrorCode.CustomText, $"Описание превышает {DescriptionMaxLength} символов");
            board.Description = NormalizeDescription(dto.Description);
        }

        board.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        return ToResDto(board, includeToken: true);
    }

    public async Task DeleteAsync(long organizationId, long boardId, Guid userId)
    {
        await _accessGuard.EnsureOrganizationAccess(organizationId, userId);

        var board = await _db.Boards.FirstOrDefaultAsync(b => b.Id == boardId);
        if (board == null || board.OrganizationId != organizationId)
            throw new CustomException(ErrorCode.BoardNotFound);

        _db.Boards.Remove(board);
        await _db.SaveChangesAsync();
    }

    public async Task<BoardResDto> UpdatePublicAsync(long organizationId, long boardId, UpdateBoardPublicReqDto dto, Guid userId)
    {
        await _accessGuard.EnsureOrganizationAccess(organizationId, userId);

        var board = await _db.Boards.FirstOrDefaultAsync(b => b.Id == boardId);
        if (board == null || board.OrganizationId != organizationId)
            throw new CustomException(ErrorCode.BoardNotFound);

        if (dto.IsPublic)
        {
            if (dto.RegenerateToken || string.IsNullOrWhiteSpace(board.PublicToken))
                board.PublicToken = Guid.NewGuid().ToString("N");
        }
        else
        {
            board.PublicToken = null;
        }

        board.IsPublic = dto.IsPublic;
        board.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        return ToResDto(board, includeToken: true);
    }

    public async Task<BoardDetailsResDto> GetPublicByTokenAsync(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new CustomException(ErrorCode.BoardNotFound);

        var board = await _db.Boards
            .AsNoTracking()
            .Include(b => b.Widgets)
            .FirstOrDefaultAsync(b => b.PublicToken == token);

        // Public access returns "not found" for disabled/unknown tokens (single error path).
        if (board == null || !board.IsPublic)
            throw new CustomException(ErrorCode.BoardNotFound);

        return ToDetailsDto(board, includeToken: false, placedOnly: true);
    }

    private BoardResDto ToResDto(Board board, bool includeToken)
    {
        return new BoardResDto
        {
            Id = _hash.Encode(board.Id),
            Name = board.Name,
            Description = board.Description,
            IsPublic = board.IsPublic,
            PublicToken = includeToken ? board.PublicToken : null,
            CreatedAt = board.CreatedAt,
            UpdatedAt = board.UpdatedAt
        };
    }

    private BoardDetailsResDto ToDetailsDto(Board board, bool includeToken, bool placedOnly)
    {
        var widgets = board.Widgets ?? new List<BoardWidget>();
        var filtered = placedOnly ? widgets.Where(w => w.IsPlaced) : widgets;

        return new BoardDetailsResDto
        {
            Id = _hash.Encode(board.Id),
            Name = board.Name,
            Description = board.Description,
            IsPublic = board.IsPublic,
            PublicToken = includeToken ? board.PublicToken : null,
            CreatedAt = board.CreatedAt,
            UpdatedAt = board.UpdatedAt,
            PlacedWidgets = filtered.Select(ToWidgetResDto).ToList()
        };
    }

    private BoardWidgetResDto ToWidgetResDto(BoardWidget widget)
    {
        return new BoardWidgetResDto
        {
            Id = _hash.Encode(widget.Id),
            Type = widget.Type,
            Title = widget.Title,
            IsPlaced = widget.IsPlaced,
            X = widget.X,
            Y = widget.Y,
            W = widget.W,
            H = widget.H,
            DataJson = widget.DataJson,
            TextHtml = widget.TextHtml,
            SourceMessageId = widget.SourceMessageId,
            CreatedAt = widget.CreatedAt,
            UpdatedAt = widget.UpdatedAt
        };
    }

    private static void ValidateName(string name, string? description)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new CustomException(ErrorCode.CustomText, "Название board обязательно");
        if (name.Length > NameMaxLength)
            throw new CustomException(ErrorCode.CustomText, $"Название превышает {NameMaxLength} символов");
        if (description != null && description.Length > DescriptionMaxLength)
            throw new CustomException(ErrorCode.CustomText, $"Описание превышает {DescriptionMaxLength} символов");
    }

    private static string? NormalizeDescription(string? description)
    {
        return string.IsNullOrWhiteSpace(description) ? null : description.Trim();
    }
}
