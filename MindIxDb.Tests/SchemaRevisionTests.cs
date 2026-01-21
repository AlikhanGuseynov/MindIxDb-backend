using System.Text.Json;
using MindIxDb.Domain.Entities;
using MindIxDb.Domain.Enums;
using mindixdb.Infrastructure.DbContexts;
using Xunit;

public class SchemaRevisionTests
{
    [Fact]
    public void ApplyDraftChanges_UpdatesDescriptionsAndReferences()
    {
        var published = new List<TableSchemaDto>
        {
            new()
            {
                Id = 10,
                Name = "orders",
                Description = "Orders table",
                Columns = new List<ColumnSchemaDto>
                {
                    new()
                    {
                        Id = 100,
                        Name = "user_id",
                        Type = "int",
                        Description = "Old description",
                        IsPrimaryKey = false,
                        IsForeignKey = false
                    }
                }
            },
            new()
            {
                Id = 20,
                Name = "users",
                Columns = new List<ColumnSchemaDto>
                {
                    new()
                    {
                        Id = 200,
                        Name = "id",
                        Type = "int",
                        IsPrimaryKey = true,
                        IsForeignKey = false
                    }
                }
            }
        };

        var changes = new List<SchemaChange>
        {
            new()
            {
                TargetType = SchemaChangeTargetType.Column,
                TargetKey = "table:10:column:100",
                Property = SchemaChangeProperty.Description,
                NewValueJson = JsonSerializer.Serialize("Updated column"),
                CreatedAtUtc = DateTime.UtcNow.AddMinutes(-2)
            },
            new()
            {
                TargetType = SchemaChangeTargetType.Column,
                TargetKey = "table:10:column:100",
                Property = SchemaChangeProperty.Reference,
                NewValueJson = JsonSerializer.Serialize(new ReferenceChangeDto
                {
                    ReferenceTableId = 20,
                    ReferenceColumnId = 200
                }),
                CreatedAtUtc = DateTime.UtcNow.AddMinutes(-1)
            },
            new()
            {
                TargetType = SchemaChangeTargetType.Table,
                TargetKey = "table:10",
                Property = SchemaChangeProperty.Description,
                NewValueJson = JsonSerializer.Serialize("Updated table"),
                CreatedAtUtc = DateTime.UtcNow
            }
        };

        var result = SchemaDraftApplier.Apply(published, changes);
        var table = result.First(t => t.Id == 10);
        var column = table.Columns.First(c => c.Id == 100);

        Assert.Equal("Updated table", table.Description);
        Assert.Equal("Updated column", column.Description);
        Assert.True(column.IsForeignKey);
        Assert.Equal(20, column.ReferenceTableId);
        Assert.Equal(200, column.ReferenceColumnId);
    }

    [Fact]
    public async Task RestoreDraftToChange_CancelsLaterChanges()
    {
        await using var db = TestDbFactory.CreateContext();
        var projectId = 1L;
        var databaseId = 2L;
        var userId = Guid.NewGuid();

        db.Projects.Add(new Project { Id = projectId, Name = "Project", OrganizationId = 1, CreatedAt = DateTime.UtcNow });
        db.ProjectMembers.Add(new ProjectMember { ProjectId = projectId, UserId = userId, Role = UserRole.Admin });
        db.Databases.Add(new Database { Id = databaseId, ProjectId = projectId, Name = "db", Host = "h", Port = 1, Username = "u", PasswordEncrypted = "p", DatabaseName = "d", Type = DatabaseType.PostgreSql, CreatedAt = DateTime.UtcNow, CreatedById = userId });

        var targetChange = new SchemaChange
        {
            DatabaseId = databaseId,
            UserId = userId,
            TargetType = SchemaChangeTargetType.Table,
            TargetKey = "table:1",
            Property = SchemaChangeProperty.Description,
            CreatedAtUtc = DateTime.UtcNow.AddMinutes(-5)
        };

        var laterChange = new SchemaChange
        {
            DatabaseId = databaseId,
            UserId = userId,
            TargetType = SchemaChangeTargetType.Table,
            TargetKey = "table:1",
            Property = SchemaChangeProperty.Description,
            CreatedAtUtc = DateTime.UtcNow.AddMinutes(-1)
        };

        db.SchemaChanges.AddRange(targetChange, laterChange);
        await db.SaveChangesAsync();

        var service = CreateSchemaRevisionService(db);
        await service.RestoreDraftToChangeAsync(projectId, databaseId, userId, targetChange.Id);

        Assert.False(targetChange.IsCanceled);
        Assert.True(laterChange.IsCanceled);
    }

    [Fact]
    public async Task PublishAsync_AppliesChangesAndCreatesVersion()
    {
        await using var db = TestDbFactory.CreateContext();
        var projectId = 10L;
        var databaseId = 11L;
        var userId = Guid.NewGuid();

        db.Projects.Add(new Project { Id = projectId, Name = "Project", OrganizationId = 1, CreatedAt = DateTime.UtcNow });
        db.ProjectMembers.Add(new ProjectMember { ProjectId = projectId, UserId = userId, Role = UserRole.Admin });

        var table = new Table { Id = 100, DatabaseId = databaseId, Name = "orders" };
        var column = new Column { Id = 200, TableId = table.Id, Name = "user_id", Type = "int" };
        table.Columns.Add(column);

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
            CreatedById = userId,
            Tables = new List<Table> { table }
        });

        db.SchemaChanges.Add(new SchemaChange
        {
            DatabaseId = databaseId,
            UserId = userId,
            TargetType = SchemaChangeTargetType.Column,
            TargetKey = "table:100:column:200",
            Property = SchemaChangeProperty.Description,
            NewValueJson = JsonSerializer.Serialize("New description"),
            CreatedAtUtc = DateTime.UtcNow.AddMinutes(-1)
        });

        db.SchemaChanges.Add(new SchemaChange
        {
            DatabaseId = databaseId,
            UserId = userId,
            TargetType = SchemaChangeTargetType.Column,
            TargetKey = "table:100:column:200",
            Property = SchemaChangeProperty.Reference,
            NewValueJson = JsonSerializer.Serialize(new ReferenceChangeDto
            {
                ReferenceTableId = 100,
                ReferenceColumnId = 200
            }),
            CreatedAtUtc = DateTime.UtcNow
        });

        await db.SaveChangesAsync();

        var service = CreateSchemaRevisionService(db);
        var result = await service.PublishAsync(projectId, databaseId, userId, new PublishSchemaReqDto { Comment = "Publish" });

        Assert.Equal(1, result.VersionNumber);
        Assert.Equal("New description", column.Description);
        Assert.True(column.IsForeignKey);
        Assert.NotNull(db.SchemaEntityCheckpoints.FirstOrDefault(c => c.VersionNumber == 1));
    }

    [Fact]
    public async Task PublishAsync_RequiresAdmin()
    {
        await using var db = TestDbFactory.CreateContext();
        var projectId = 20L;
        var databaseId = 21L;
        var userId = Guid.NewGuid();

        db.Projects.Add(new Project { Id = projectId, Name = "Project", OrganizationId = 1, CreatedAt = DateTime.UtcNow });
        db.ProjectMembers.Add(new ProjectMember { ProjectId = projectId, UserId = userId, Role = UserRole.Viewer });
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

        db.SchemaChanges.Add(new SchemaChange
        {
            DatabaseId = databaseId,
            UserId = userId,
            TargetType = SchemaChangeTargetType.Table,
            TargetKey = "table:1",
            Property = SchemaChangeProperty.Description,
            NewValueJson = JsonSerializer.Serialize("Change"),
            CreatedAtUtc = DateTime.UtcNow
        });

        await db.SaveChangesAsync();

        var service = CreateSchemaRevisionService(db);

        var exception = await Assert.ThrowsAsync<CustomException>(() =>
            service.PublishAsync(projectId, databaseId, userId, new PublishSchemaReqDto()));

        Assert.Equal(ErrorCode.OnlyAdminCanDoIt, exception.Errors.First().Code);
    }

    private static SchemaRevisionService CreateSchemaRevisionService(AppDbContext db)
    {
        var accessGuard = new AccessGuard(db);
        var databaseService = new FakeDatabaseService();
        return new SchemaRevisionService(accessGuard, db, databaseService);
    }

    private sealed class FakeDatabaseService : IDatabaseService
    {
        public Task<DatabaseResDto> CreateAsync(long projectId, CreateDatabaseReqDto dto, Guid userId) => throw new NotImplementedException();
        public Task<IEnumerable<DatabaseResDto>> GetAllAsync(long projectId, Guid userId) => throw new NotImplementedException();
        public Task<DatabaseResDto> GetAsync(long projectId, long databaseId, Guid userId) => throw new NotImplementedException();
        public Task UpdateAsync(long projectId, long databaseId, UpdateDatabaseReqDto dto, Guid userId) => throw new NotImplementedException();
        public Task DeleteAsync(long projectId, long databaseId, Guid userId) => throw new NotImplementedException();
        public Task<bool> TestConnectionAsync(CreateDatabaseReqDto dto) => throw new NotImplementedException();
        public Task<List<TableSchemaDto>> GetSchemaAsync(long projectId, long databaseId, Guid userId) => throw new NotImplementedException();
        public Task<List<TableSchemaForPromptDto>> GetSchemaForPromptAsync(long projectId, long databaseId, Guid userId) => throw new NotImplementedException();
    }
}
