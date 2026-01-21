using Microsoft.EntityFrameworkCore;
using MindIxDb.Application.DTOs;
using mindixdb.Infrastructure.DbContexts;
using Xunit;

public class BoardFeatureTests
{
    [Fact]
    public async Task BoardCrud_RequiresProjectAccess()
    {
        await using var db = TestDbFactory.CreateContext();
        var userId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();

        db.ProjectMembers.Add(new ProjectMember
        {
            ProjectId = 1,
            UserId = userId,
            Role = UserRole.Admin
        });

        await db.SaveChangesAsync();

        var guard = new AccessGuard(db);
        var hash = new HashIdEncoder();
        var service = new BoardService(db, guard, hash);

        var board = await service.CreateAsync(1, new CreateBoardReqDto { Name = "Main" }, userId);
        var list = await service.GetListAsync(1, userId, null);

        Assert.Single(list);
        Assert.Equal(board.Id, list[0].Id);

        var details = await service.GetByIdAsync(1, hash.Decode(board.Id), userId);
        Assert.Equal(board.Id, details.Id);

        await service.DeleteAsync(1, hash.Decode(board.Id), userId);
        var listAfter = await service.GetListAsync(1, userId, null);
        Assert.Empty(listAfter);

        var ex = await Assert.ThrowsAsync<CustomException>(() =>
            service.CreateAsync(1, new CreateBoardReqDto { Name = "Forbidden" }, otherUserId));
        Assert.Contains(ex.Errors, error => error.Code == ErrorCode.DoseNotHaveAccessToProject);
    }

    [Fact]
    public async Task SendFromMessage_CreatesUnplacedWidget()
    {
        await using var db = TestDbFactory.CreateContext();
        var userId = Guid.NewGuid();

        db.ProjectMembers.Add(new ProjectMember
        {
            ProjectId = 2,
            UserId = userId,
            Role = UserRole.Admin
        });

        var board = new Board
        {
            ProjectId = 2,
            Name = "Board",
            CreatedByUserId = userId
        };

        var chat = new Chat
        {
            Id = 10,
            ProjectId = 2,
            OwnerId = userId
        };

        var messageId = Guid.NewGuid();
        var message = new Message
        {
            Id = messageId,
            ChatId = chat.Id,
            Chat = chat,
            SenderId = userId,
            Status = MessageStatus.Success
        };

        message.Parts.Add(new MessagePart
        {
            Id = Guid.NewGuid(),
            MessageId = messageId,
            Order = 1,
            Type = "Table",
            PayloadJson = "{\"title\":\"Payload\"}"
        });

        db.Boards.Add(board);
        db.Chats.Add(chat);
        db.Messages.Add(message);

        await db.SaveChangesAsync();

        var guard = new AccessGuard(db);
        var hash = new HashIdEncoder();
        var service = new BoardWidgetService(db, guard, hash);

        var widget = await service.SendFromMessageAsync(2, board.Id, new SendFromMessageReqDto
        {
            MessageId = messageId,
            ResultKind = "table"
        }, userId);

        Assert.False(widget.IsPlaced);
        Assert.NotNull(widget.DataJson);

        var unplaced = await service.GetUnplacedAsync(2, board.Id, userId);
        Assert.Single(unplaced);
    }

    [Fact]
    public async Task PlaceWidget_MovesFromUnplaced()
    {
        await using var db = TestDbFactory.CreateContext();
        var userId = Guid.NewGuid();

        db.ProjectMembers.Add(new ProjectMember
        {
            ProjectId = 3,
            UserId = userId,
            Role = UserRole.Admin
        });

        var board = new Board
        {
            ProjectId = 3,
            Name = "Board",
            CreatedByUserId = userId
        };

        var widget = new BoardWidget
        {
            Board = board,
            Type = BoardWidgetType.Text,
            IsPlaced = false
        };

        db.Boards.Add(board);
        db.BoardWidgets.Add(widget);
        await db.SaveChangesAsync();

        var guard = new AccessGuard(db);
        var hash = new HashIdEncoder();
        var service = new BoardWidgetService(db, guard, hash);

        await service.PlaceAsync(3, board.Id, widget.Id, new PlaceWidgetReqDto
        {
            X = 0,
            Y = 1,
            W = 4,
            H = 2
        }, userId);

        var unplaced = await service.GetUnplacedAsync(3, board.Id, userId);
        Assert.Empty(unplaced);

        var saved = await db.BoardWidgets.FirstAsync();
        Assert.True(saved.IsPlaced);
        Assert.Equal(4, saved.W);
    }

    [Fact]
    public async Task UpdateLayoutBatch_PersistsPositions()
    {
        await using var db = TestDbFactory.CreateContext();
        var userId = Guid.NewGuid();

        db.ProjectMembers.Add(new ProjectMember
        {
            ProjectId = 4,
            UserId = userId,
            Role = UserRole.Admin
        });

        var board = new Board
        {
            ProjectId = 4,
            Name = "Board",
            CreatedByUserId = userId
        };

        var widget1 = new BoardWidget
        {
            Board = board,
            Type = BoardWidgetType.Text,
            IsPlaced = true
        };

        var widget2 = new BoardWidget
        {
            Board = board,
            Type = BoardWidgetType.TableResult,
            IsPlaced = true
        };

        db.Boards.Add(board);
        db.BoardWidgets.AddRange(widget1, widget2);
        await db.SaveChangesAsync();

        var guard = new AccessGuard(db);
        var hash = new HashIdEncoder();
        var service = new BoardWidgetService(db, guard, hash);

        await service.UpdateLayoutBatchAsync(4, board.Id, new UpdateLayoutBatchReqDto
        {
            Items = new List<UpdateLayoutItemReqDto>
            {
                new()
                {
                    WidgetId = hash.Encode(widget1.Id),
                    X = 1,
                    Y = 1,
                    W = 4,
                    H = 3
                },
                new()
                {
                    WidgetId = hash.Encode(widget2.Id),
                    X = 2,
                    Y = 0,
                    W = 6,
                    H = 2
                }
            }
        }, userId);

        var widgets = await db.BoardWidgets.OrderBy(w => w.Id).ToListAsync();
        Assert.Equal(1, widgets[0].X);
        Assert.Equal(6, widgets[1].W);
        Assert.True(widgets.All(w => w.IsPlaced));
    }

    [Fact]
    public async Task PublicBoard_ReturnsPlacedOnlyAndRespectsToggle()
    {
        await using var db = TestDbFactory.CreateContext();
        var userId = Guid.NewGuid();

        db.ProjectMembers.Add(new ProjectMember
        {
            ProjectId = 5,
            UserId = userId,
            Role = UserRole.Admin
        });

        var board = new Board
        {
            ProjectId = 5,
            Name = "Public Board",
            CreatedByUserId = userId
        };

        var placed = new BoardWidget
        {
            Board = board,
            Type = BoardWidgetType.Text,
            IsPlaced = true,
            X = 0,
            Y = 0,
            W = 2,
            H = 2
        };

        var unplaced = new BoardWidget
        {
            Board = board,
            Type = BoardWidgetType.ChartResult,
            IsPlaced = false
        };

        db.Boards.Add(board);
        db.BoardWidgets.AddRange(placed, unplaced);
        await db.SaveChangesAsync();

        var guard = new AccessGuard(db);
        var hash = new HashIdEncoder();
        var service = new BoardService(db, guard, hash);

        var updated = await service.UpdatePublicAsync(5, board.Id, new UpdateBoardPublicReqDto
        {
            IsPublic = true,
            RegenerateToken = true
        }, userId);

        var publicView = await service.GetPublicByTokenAsync(updated.PublicToken!);
        Assert.Single(publicView.PlacedWidgets);

        await service.UpdatePublicAsync(5, board.Id, new UpdateBoardPublicReqDto
        {
            IsPublic = false,
            RegenerateToken = false
        }, userId);

        await Assert.ThrowsAsync<CustomException>(() => service.GetPublicByTokenAsync(updated.PublicToken!));
    }
}
