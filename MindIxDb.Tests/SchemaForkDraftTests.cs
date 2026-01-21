using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MindIxDb.Domain.Entities;
using MindIxDb.Domain.Enums;
using mindixdb.Infrastructure.DbContexts;
using Xunit;

public class SchemaForkDraftTests
{
    [Fact]
    public async Task SaveDraftToFork_CreatesForkAndMovesChanges()
    {
        await using var db = TestDbFactory.CreateContext();
        var (projectId, databaseId, userId) = SeedProjectWithDatabase(db);
        db.SchemaPublishedVersions.Add(new SchemaPublishedVersion
        {
            DatabaseId = databaseId,
            VersionNumber = 1,
            PublishedByUserId = userId,
            PublishedAtUtc = DateTime.UtcNow
        });

        db.SchemaChanges.Add(new SchemaChange
        {
            DatabaseId = databaseId,
            UserId = userId,
            Scope = SchemaChangeScope.Draft,
            TargetType = SchemaChangeTargetType.Table,
            TargetKey = "table:1",
            Property = SchemaChangeProperty.Description,
            NewValueJson = JsonSerializer.Serialize("Draft"),
            CreatedAtUtc = DateTime.UtcNow.AddMinutes(-2)
        });

        await db.SaveChangesAsync();

        var service = CreateSchemaRevisionService(db, BuildSchema());
        var result = await service.SaveDraftToForkAsync(projectId, databaseId, userId, new SaveDraftToForkReqDto());

        var fork = await db.SchemaForks.FirstOrDefaultAsync();
        Assert.NotNull(fork);
        Assert.Equal(result.Id, fork!.Id);

        var draftChange = await db.SchemaChanges.FirstAsync(c => c.Scope == SchemaChangeScope.Draft);
        var forkChange = await db.SchemaChanges.FirstAsync(c => c.Scope == SchemaChangeScope.Fork);

        Assert.True(draftChange.IsCanceled);
        Assert.Equal(fork.Id, forkChange.ForkId);
    }

    [Fact]
    public async Task DraftChanges_DoNotAffectForkSchema()
    {
        await using var db = TestDbFactory.CreateContext();
        var (projectId, databaseId, userId) = SeedProjectWithDatabase(db);
        db.SchemaPublishedVersions.Add(new SchemaPublishedVersion
        {
            DatabaseId = databaseId,
            VersionNumber = 1,
            PublishedByUserId = userId,
            PublishedAtUtc = DateTime.UtcNow
        });

        var fork = new SchemaFork
        {
            Id = 10,
            DatabaseId = databaseId,
            UserId = userId,
            BasePublishedVersionNumber = 1,
            CreatedAtUtc = DateTime.UtcNow.AddMinutes(-10),
            UpdatedAtUtc = DateTime.UtcNow.AddMinutes(-10)
        };
        db.SchemaForks.Add(fork);

        db.SchemaChanges.Add(new SchemaChange
        {
            DatabaseId = databaseId,
            UserId = userId,
            Scope = SchemaChangeScope.Fork,
            ForkId = fork.Id,
            TargetType = SchemaChangeTargetType.Table,
            TargetKey = "table:1",
            Property = SchemaChangeProperty.Description,
            NewValueJson = JsonSerializer.Serialize("Fork"),
            CreatedAtUtc = DateTime.UtcNow.AddMinutes(-5)
        });

        db.SchemaChanges.Add(new SchemaChange
        {
            DatabaseId = databaseId,
            UserId = userId,
            Scope = SchemaChangeScope.Draft,
            TargetType = SchemaChangeTargetType.Table,
            TargetKey = "table:1",
            Property = SchemaChangeProperty.Description,
            NewValueJson = JsonSerializer.Serialize("Draft"),
            CreatedAtUtc = DateTime.UtcNow.AddMinutes(-1)
        });

        await db.SaveChangesAsync();

        var service = CreateSchemaRevisionService(db, BuildSchema());
        var forkSchema = await service.GetForkSchemaAsync(projectId, databaseId, userId);

        Assert.Equal("Fork", forkSchema.First().Description);
    }

    [Fact]
    public async Task GetSchemaForPrompt_UsesForkSchema()
    {
        await using var db = TestDbFactory.CreateContext();
        var (projectId, databaseId, userId) = SeedProjectWithDatabase(db);
        db.SchemaPublishedVersions.Add(new SchemaPublishedVersion
        {
            DatabaseId = databaseId,
            VersionNumber = 1,
            PublishedByUserId = userId,
            PublishedAtUtc = DateTime.UtcNow
        });

        var fork = new SchemaFork
        {
            Id = 10,
            DatabaseId = databaseId,
            UserId = userId,
            BasePublishedVersionNumber = 1,
            CreatedAtUtc = DateTime.UtcNow.AddMinutes(-10),
            UpdatedAtUtc = DateTime.UtcNow.AddMinutes(-10)
        };
        db.SchemaForks.Add(fork);

        db.SchemaChanges.Add(new SchemaChange
        {
            DatabaseId = databaseId,
            UserId = userId,
            Scope = SchemaChangeScope.Fork,
            ForkId = fork.Id,
            TargetType = SchemaChangeTargetType.Column,
            TargetKey = "table:1:column:10",
            Property = SchemaChangeProperty.Description,
            NewValueJson = JsonSerializer.Serialize("Forked"),
            CreatedAtUtc = DateTime.UtcNow
        });

        await db.SaveChangesAsync();

        var service = CreateSchemaRevisionService(db, BuildSchema());
        var promptSchema = await service.GetSchemaForPromptAsync(projectId, databaseId, userId);

        Assert.Equal("Forked", promptSchema.First().Columns.First().Description);
    }

    [Fact]
    public async Task DraftLayout_AppliesOnlyInDraftMode()
    {
        await using var db = TestDbFactory.CreateContext();
        var (projectId, databaseId, userId) = SeedProjectWithDatabase(db);
        db.SchemaPublishedVersions.Add(new SchemaPublishedVersion
        {
            DatabaseId = databaseId,
            VersionNumber = 1,
            PublishedByUserId = userId,
            PublishedAtUtc = DateTime.UtcNow
        });

        db.SchemaLayoutPublished.Add(new SchemaLayoutPublished
        {
            DatabaseId = databaseId,
            ViewportJson = JsonSerializer.Serialize(new ViewportDto { X = 1, Y = 2, Zoom = 1 }),
            NodesJson = JsonSerializer.Serialize(new[]
            {
                new NodePosDto { TableId = 1, X = 5, Y = 6 }
            }),
            UpdatedAtUtc = DateTime.UtcNow,
            UpdatedByUserId = userId
        });

        await db.SaveChangesAsync();

        var service = CreateSchemaRevisionService(db, BuildSchema());
        await service.UpsertDraftLayoutAsync(projectId, databaseId, userId, new UpsertLayoutReqDto
        {
            Viewport = new ViewportDto { X = 9, Y = 9, Zoom = 2 },
            Nodes = new[]
            {
                new NodePosDto { TableId = 1, X = 20, Y = 30, Width = 100, Height = 80 }
            }
        });

        var globalState = await service.GetSchemaStateAsync(projectId, databaseId, userId, "global");
        var draftState = await service.GetSchemaStateAsync(projectId, databaseId, userId, "draft");

        Assert.Equal(1, globalState.Viewport.X);
        Assert.Equal(9, draftState.Viewport.X);
        Assert.Equal(5, globalState.Schema.First().Ui!.X);
        Assert.Equal(20, draftState.Schema.First().Ui!.X);
    }

    private static SchemaRevisionService CreateSchemaRevisionService(AppDbContext db, List<TableSchemaDto> schema)
    {
        var accessGuard = new AccessGuard(db);
        var databaseService = new FakeDatabaseService(schema);
        return new SchemaRevisionService(accessGuard, db, databaseService);
    }

    private static (long projectId, long databaseId, Guid userId) SeedProjectWithDatabase(AppDbContext db)
    {
        var projectId = 1L;
        var databaseId = 2L;
        var userId = Guid.NewGuid();

        db.Projects.Add(new Project { Id = projectId, Name = "Project", OrganizationId = 1, CreatedAt = DateTime.UtcNow });
        db.ProjectMembers.Add(new ProjectMember { ProjectId = projectId, UserId = userId, Role = UserRole.Admin });
        db.Databases.Add(new Database
        {
            Id = databaseId,
            ProjectId = projectId,
            Name = "db",
            Host = "h",
            Port = 1,
            Username = "u",
            PasswordEncrypted = "p",
            DatabaseName = "d",
            Type = DatabaseType.PostgreSql,
            CreatedAt = DateTime.UtcNow,
            CreatedById = userId
        });

        return (projectId, databaseId, userId);
    }

    private static List<TableSchemaDto> BuildSchema()
    {
        return new List<TableSchemaDto>
        {
            new()
            {
                Id = 1,
                Name = "orders",
                Description = "Published",
                Columns = new List<ColumnSchemaDto>
                {
                    new()
                    {
                        Id = 10,
                        Name = "id",
                        Type = "int",
                        IsPrimaryKey = true
                    }
                }
            }
        };
    }

    private sealed class FakeDatabaseService : IDatabaseService
    {
        private readonly List<TableSchemaDto> _schema;

        public FakeDatabaseService(List<TableSchemaDto> schema)
        {
            _schema = schema;
        }

        public Task<DatabaseResDto> CreateAsync(long projectId, CreateDatabaseReqDto dto, Guid userId) => throw new NotImplementedException();
        public Task<IEnumerable<DatabaseResDto>> GetAllAsync(long projectId, Guid userId) => throw new NotImplementedException();
        public Task<DatabaseResDto> GetAsync(long projectId, long databaseId, Guid userId) => throw new NotImplementedException();
        public Task UpdateAsync(long projectId, long databaseId, UpdateDatabaseReqDto dto, Guid userId) => throw new NotImplementedException();
        public Task DeleteAsync(long projectId, long databaseId, Guid userId) => throw new NotImplementedException();
        public Task<bool> TestConnectionAsync(CreateDatabaseReqDto dto) => throw new NotImplementedException();
        public Task<List<TableSchemaDto>> GetSchemaAsync(long projectId, long databaseId, Guid userId)
        {
            var clone = _schema.Select(t => new TableSchemaDto
                {
                    Id = t.Id,
                    Name = t.Name,
                    DisplayName = t.DisplayName,
                    Description = t.Description,
                    Columns = t.Columns.Select(c => new ColumnSchemaDto
                    {
                        Id = c.Id,
                        Name = c.Name,
                        Type = c.Type,
                        Description = c.Description,
                        IsPrimaryKey = c.IsPrimaryKey,
                        IsForeignKey = c.IsForeignKey,
                        ReferenceTableId = c.ReferenceTableId,
                        ReferenceColumnId = c.ReferenceColumnId
                    }).ToList()
                })
                .ToList();

            return Task.FromResult(clone);
        }
        public Task<List<TableSchemaForPromptDto>> GetSchemaForPromptAsync(long projectId, long databaseId, Guid userId) => throw new NotImplementedException();
    }
}
