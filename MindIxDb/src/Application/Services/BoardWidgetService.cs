using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;
using MindIxDb.Application.DTOs;

public class BoardWidgetService : IBoardWidgetService
{
    private const int TitleMaxLength = 200;
    private readonly IAccessGuard _accessGuard;
    private readonly AppDbContext _db;
    private readonly IHashIdEncoder _hash;

    public BoardWidgetService(AppDbContext db, IAccessGuard accessGuard, IHashIdEncoder hash)
    {
        _db = db;
        _accessGuard = accessGuard;
        _hash = hash;
    }

    public async Task<List<BoardWidgetResDto>> GetUnplacedAsync(long organizationId, long boardId, Guid userId)
    {
        await EnsureBoardAccessAsync(organizationId, boardId, userId);

        var widgets = await _db.BoardWidgets
            .AsNoTracking()
            .Where(w => w.BoardId == boardId && !w.IsPlaced)
            .OrderByDescending(w => w.CreatedAt)
            .ToListAsync();

        return widgets.Select(ToResDto).ToList();
    }

    public async Task<BoardWidgetResDto> CreateTextAsync(long organizationId, long boardId, CreateTextWidgetReqDto dto, Guid userId)
    {
        var board = await GetBoardAsync(organizationId, boardId, userId);

        var widget = new BoardWidget
        {
            BoardId = boardId,
            Type = BoardWidgetType.Text,
            Title = NormalizeTitle(dto.Title),
            TextHtml = NormalizeText(dto.TextHtml),
            IsPlaced = false,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        board.UpdatedAt = DateTime.UtcNow;
        _db.BoardWidgets.Add(widget);
        await _db.SaveChangesAsync();

        return ToResDto(widget);
    }

    public async Task<BoardWidgetResDto> SendFromMessageAsync(long organizationId, long boardId, SendFromMessageReqDto dto, Guid userId)
    {
        var board = await GetBoardAsync(organizationId, boardId, userId);

        if (dto.MessageId == Guid.Empty)
            throw new CustomException(ErrorCode.CustomText, "messageId is required");

        var kind = NormalizeResultKind(dto.ResultKind);
        if (kind == null)
            throw new CustomException(ErrorCode.CustomText, "resultKind must be 'table' or 'chart'");

        var message = await _db.Messages
            .Include(m => m.Chat)
            .ThenInclude(c => c.Project)
            .Include(m => m.Parts)
            .FirstOrDefaultAsync(m => m.Id == dto.MessageId);

        if (message == null)
            throw new CustomException(ErrorCode.CustomText, "Message not found");

        // Проверяем, что проект сообщения принадлежит той же организации
        if (message.Chat.Project.OrganizationId != organizationId)
            throw new CustomException(ErrorCode.Forbidden);

        // Проверяем, что пользователь имеет доступ к проекту сообщения
        var hasProjectAccess = await _db.ProjectMembers
            .AnyAsync(pm => pm.ProjectId == message.Chat.ProjectId && pm.UserId == userId);

        if (!hasProjectAccess)
            throw new CustomException(ErrorCode.Forbidden);

        var partType = kind == BoardWidgetType.TableResult ? "Table" : "Chart";
        var part = message.Parts
            .OrderByDescending(p => p.Order)
            .FirstOrDefault(p => string.Equals(p.Type, partType, StringComparison.OrdinalIgnoreCase));

        if (part == null)
            throw new CustomException(ErrorCode.CustomText, $"Message does not contain {partType} result");

        var widget = new BoardWidget
        {
            BoardId = boardId,
            Type = kind.Value,
            Title = NormalizeTitle(dto.Title ?? TryReadTitle(part.PayloadJson)),
            DataJson = part.PayloadJson,
            SourceMessageId = dto.MessageId,
            IsPlaced = false,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        board.UpdatedAt = DateTime.UtcNow;
        _db.BoardWidgets.Add(widget);
        await _db.SaveChangesAsync();

        return ToResDto(widget);
    }

    public async Task<BoardWidgetResDto> PlaceAsync(long organizationId, long boardId, long widgetId, PlaceWidgetReqDto dto, Guid userId)
    {
        var board = await GetBoardAsync(organizationId, boardId, userId);
        ValidateLayout(dto.X, dto.Y, dto.W, dto.H);

        var widget = await _db.BoardWidgets.FirstOrDefaultAsync(w => w.Id == widgetId && w.BoardId == boardId);
        if (widget == null)
            throw new CustomException(ErrorCode.BoardWidgetNotFound);

        ApplyLayout(widget, dto.X, dto.Y, dto.W, dto.H);
        widget.IsPlaced = true;
        widget.UpdatedAt = DateTime.UtcNow;
        board.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        return ToResDto(widget);
    }

    public async Task UpdateLayoutBatchAsync(long organizationId, long boardId, UpdateLayoutBatchReqDto dto, Guid userId)
    {
        var board = await GetBoardAsync(organizationId, boardId, userId);

        if (dto.Items == null || dto.Items.Count == 0)
            throw new CustomException(ErrorCode.CustomText, "Layout items are required");

        var layoutById = new Dictionary<long, UpdateLayoutItemReqDto>();
        foreach (var item in dto.Items)
        {
            if (item == null)
                continue;

            var widgetId = _hash.Decode(item.WidgetId);
            ValidateLayout(item.X, item.Y, item.W, item.H);
            layoutById[widgetId] = item;
        }

        var widgetIds = layoutById.Keys.ToList();
        var widgets = await _db.BoardWidgets
            .Where(w => w.BoardId == boardId && widgetIds.Contains(w.Id))
            .ToListAsync();

        if (widgets.Count != widgetIds.Count)
            throw new CustomException(ErrorCode.BoardWidgetNotFound);

        foreach (var widget in widgets)
        {
            var layout = layoutById[widget.Id];
            ApplyLayout(widget, layout.X, layout.Y, layout.W, layout.H);
            widget.IsPlaced = true;
            widget.UpdatedAt = DateTime.UtcNow;
        }

        board.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }

    public async Task UpdateLayoutBatchPublicAsync(string publicToken, UpdateLayoutBatchReqDto dto)
    {
        if (string.IsNullOrWhiteSpace(publicToken))
            throw new CustomException(ErrorCode.BoardNotFound);

        var board = await _db.Boards
            .FirstOrDefaultAsync(b => b.PublicToken == publicToken);

        if (board == null || !board.IsPublic)
            throw new CustomException(ErrorCode.BoardNotFound);

        if (dto.Items == null || dto.Items.Count == 0)
            throw new CustomException(ErrorCode.CustomText, "Layout items are required");

        var layoutById = new Dictionary<long, UpdateLayoutItemReqDto>();
        foreach (var item in dto.Items)
        {
            if (item == null)
                continue;

            var widgetId = _hash.Decode(item.WidgetId);
            ValidateLayout(item.X, item.Y, item.W, item.H);
            layoutById[widgetId] = item;
        }

        var widgetIds = layoutById.Keys.ToList();
        var widgets = await _db.BoardWidgets
            .Where(w => w.BoardId == board.Id && widgetIds.Contains(w.Id))
            .ToListAsync();

        if (widgets.Count != widgetIds.Count)
            throw new CustomException(ErrorCode.BoardWidgetNotFound);

        foreach (var widget in widgets)
        {
            var layout = layoutById[widget.Id];
            ApplyLayout(widget, layout.X, layout.Y, layout.W, layout.H);
            widget.IsPlaced = true;
            widget.UpdatedAt = DateTime.UtcNow;
        }

        board.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }

    public async Task<BoardWidgetResDto> UpdateTextAsync(long organizationId, long boardId, long widgetId, UpdateTextWidgetReqDto dto, Guid userId)
    {
        var board = await GetBoardAsync(organizationId, boardId, userId);

        var widget = await _db.BoardWidgets.FirstOrDefaultAsync(w => w.Id == widgetId && w.BoardId == boardId);
        if (widget == null)
            throw new CustomException(ErrorCode.BoardWidgetNotFound);

        if (widget.Type != BoardWidgetType.Text)
            throw new CustomException(ErrorCode.CustomText, "Only text widgets can be updated with text");

        widget.Title = NormalizeTitle(dto.Title ?? widget.Title);
        widget.TextHtml = dto.TextHtml;
        widget.UpdatedAt = DateTime.UtcNow;
        board.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        return ToResDto(widget);
    }

    public async Task<BoardWidgetResDto> UpdateTitleAsync(long organizationId, long boardId, long widgetId, UpdateWidgetTitleReqDto dto, Guid userId)
    {
        var board = await GetBoardAsync(organizationId, boardId, userId);

        var widget = await _db.BoardWidgets.FirstOrDefaultAsync(w => w.Id == widgetId && w.BoardId == boardId);
        if (widget == null)
            throw new CustomException(ErrorCode.BoardWidgetNotFound);

        widget.Title = NormalizeTitle(dto.Title);
        widget.UpdatedAt = DateTime.UtcNow;
        board.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        return ToResDto(widget);
    }

    public async Task DeleteAsync(long organizationId, long boardId, long widgetId, Guid userId)
    {
        var board = await GetBoardAsync(organizationId, boardId, userId);

        var widget = await _db.BoardWidgets.FirstOrDefaultAsync(w => w.Id == widgetId && w.BoardId == boardId);
        if (widget == null)
            throw new CustomException(ErrorCode.BoardWidgetNotFound);

        _db.BoardWidgets.Remove(widget);
        board.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }

    private async Task EnsureBoardAccessAsync(long organizationId, long boardId, Guid userId)
    {
        await _accessGuard.EnsureOrganizationAccess(organizationId, userId);

        var exists = await _db.Boards
            .AsNoTracking()
            .AnyAsync(b => b.Id == boardId && b.OrganizationId == organizationId);

        if (!exists)
            throw new CustomException(ErrorCode.BoardNotFound);
    }

    private async Task<Board> GetBoardAsync(long organizationId, long boardId, Guid userId)
    {
        await _accessGuard.EnsureOrganizationAccess(organizationId, userId);

        var board = await _db.Boards.FirstOrDefaultAsync(b => b.Id == boardId && b.OrganizationId == organizationId);
        if (board == null)
            throw new CustomException(ErrorCode.BoardNotFound);

        return board;
    }

    private BoardWidgetResDto ToResDto(BoardWidget widget)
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

    private static BoardWidgetType? NormalizeResultKind(string? kind)
    {
        if (string.IsNullOrWhiteSpace(kind))
            return null;

        if (string.Equals(kind, "table", StringComparison.OrdinalIgnoreCase))
            return BoardWidgetType.TableResult;
        if (string.Equals(kind, "chart", StringComparison.OrdinalIgnoreCase))
            return BoardWidgetType.ChartResult;

        return null;
    }

    private static string? TryReadTitle(string payloadJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(payloadJson);
            if (doc.RootElement.TryGetProperty("title", out var titleEl))
                return titleEl.GetString();
        }
        catch
        {
            return null;
        }

        return null;
    }

    private static string? NormalizeTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return null;

        var normalized = title.Trim();
        if (normalized.Length > TitleMaxLength)
            throw new CustomException(ErrorCode.CustomText, $"Title exceeds {TitleMaxLength} characters");

        return normalized;
    }

    private static string? NormalizeText(string? textHtml)
    {
        return string.IsNullOrWhiteSpace(textHtml) ? null : textHtml;
    }

    private static void ValidateLayout(int x, int y, int w, int h)
    {
        if (w <= 0 || h <= 0)
            throw new CustomException(ErrorCode.CustomText, "Layout w/h must be positive");

        if (x < 0 || y < 0)
            throw new CustomException(ErrorCode.CustomText, "Layout x/y must be non-negative");
    }

    private static void ApplyLayout(BoardWidget widget, int x, int y, int w, int h)
    {
        widget.X = x;
        widget.Y = y;
        widget.W = w;
        widget.H = h;
    }
}
