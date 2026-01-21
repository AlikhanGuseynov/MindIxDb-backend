using System.Text.Json;
using MindIxDb.Domain.Entities;
using MindIxDb.Domain.Enums;
using mindixdb.Infrastructure.DbContexts;
using Xunit;

public class SchemaDraftChangeHistoryTests
{
    [Fact]
    public async Task GetDraftChangesAsync_ReturnsOnlyDraftForUserAndMapsFields()
    {
        await using var db = TestDbFactory.CreateContext();
        var (projectId, databaseId, userId) = SeedProjectWithDatabase(db);
        var otherUserId = Guid.NewGuid();

        db.ProjectMembers.Add(new ProjectMember
        {
            ProjectId = projectId,
            UserId = otherUserId,
            Role = UserRole.Admin
        });

        var otherDatabaseId = 99L;
        db.Databases.Add(new Database
        {
            Id = otherDatabaseId,
            ProjectId = projectId,
            Name = "db2",
            Host = "h",
            Port = 1,
            Username = "u",
            PasswordEncrypted = "p",
            DatabaseName = "d",
            Type = DatabaseType.PostgreSql,
            CreatedAt = DateTime.UtcNow,
            CreatedById = userId
        });

        var descriptionChange = new SchemaChange
        {
            DatabaseId = databaseId,
            UserId = userId,
            Scope = SchemaChangeScope.Draft,
            TargetType = SchemaChangeTargetType.Table,
            TargetKey = "table:10",
            TableName = "orders",
            Property = SchemaChangeProperty.Description,
            OldValueJson = JsonSerializer.Serialize("Old"),
            NewValueJson = JsonSerializer.Serialize("New"),
            CreatedAtUtc = DateTime.UtcNow.AddMinutes(-5)
        };

        var referenceChange = new SchemaChange
        {
            DatabaseId = databaseId,
            UserId = userId,
            Scope = SchemaChangeScope.Draft,
            TargetType = SchemaChangeTargetType.Column,
            TargetKey = "table:10:column:20",
            TableName = "orders",
            ColumnName = "user_id",
            Property = SchemaChangeProperty.Reference,
            OldValueJson = JsonSerializer.Serialize(new ReferenceChangeDto
            {
                ReferenceTableId = 1,
                ReferenceColumnId = 2
            }),
            NewValueJson = JsonSerializer.Serialize(new ReferenceChangeDto
            {
                ReferenceTableId = 3,
                ReferenceColumnId = 4
            }),
            CreatedAtUtc = DateTime.UtcNow.AddMinutes(-4)
        };

        db.SchemaChanges.AddRange(
            descriptionChange,
            referenceChange,
            new SchemaChange
            {
                DatabaseId = otherDatabaseId,
                UserId = userId,
                Scope = SchemaChangeScope.Draft,
                TargetType = SchemaChangeTargetType.Table,
                TargetKey = "table:10",
                Property = SchemaChangeProperty.Description,
                CreatedAtUtc = DateTime.UtcNow
            },
            new SchemaChange
            {
                DatabaseId = databaseId,
                UserId = otherUserId,
                Scope = SchemaChangeScope.Draft,
                TargetType = SchemaChangeTargetType.Table,
                TargetKey = "table:10",
                Property = SchemaChangeProperty.Description,
                CreatedAtUtc = DateTime.UtcNow
            },
            new SchemaChange
            {
                DatabaseId = databaseId,
                UserId = userId,
                Scope = SchemaChangeScope.Fork,
                TargetType = SchemaChangeTargetType.Table,
                TargetKey = "table:10",
                Property = SchemaChangeProperty.Description,
                CreatedAtUtc = DateTime.UtcNow
            },
            new SchemaChange
            {
                DatabaseId = databaseId,
                UserId = userId,
                Scope = SchemaChangeScope.Draft,
                TargetType = SchemaChangeTargetType.Table,
                TargetKey = "table:10",
                Property = SchemaChangeProperty.Description,
                IsCanceled = true,
                CreatedAtUtc = DateTime.UtcNow
            },
            new SchemaChange
            {
                DatabaseId = databaseId,
                UserId = userId,
                Scope = SchemaChangeScope.Draft,
                TargetType = SchemaChangeTargetType.Table,
                TargetKey = "table:10",
                Property = SchemaChangeProperty.Description,
                IsPublished = true,
                CreatedAtUtc = DateTime.UtcNow
            });

        await db.SaveChangesAsync();

        var service = CreateSchemaRevisionService(db);
        var result = await service.GetDraftChangesAsync(
            projectId,
            databaseId,
            userId,
            50,
            0,
            "asc",
            null,
            null);

        Assert.Equal(2, result.Count);

        var descriptionItem = result.First(i => i.Id == descriptionChange.Id);
        Assert.Equal(SchemaChangeTargetType.Table, descriptionItem.TargetType);
        Assert.Equal(10, descriptionItem.TableId);
        Assert.Null(descriptionItem.ColumnId);
        Assert.Equal("orders", descriptionItem.TableName);
        Assert.Null(descriptionItem.ColumnName);
        Assert.Equal("Old", descriptionItem.OldValue);
        Assert.Equal("New", descriptionItem.NewValue);
        Assert.Null(descriptionItem.Reference);

        var referenceItem = result.First(i => i.Id == referenceChange.Id);
        Assert.Equal(SchemaChangeTargetType.Column, referenceItem.TargetType);
        Assert.Equal(10, referenceItem.TableId);
        Assert.Equal(20, referenceItem.ColumnId);
        Assert.Equal("orders", referenceItem.TableName);
        Assert.Equal("user_id", referenceItem.ColumnName);
        Assert.Null(referenceItem.OldValue);
        Assert.Null(referenceItem.NewValue);
        Assert.NotNull(referenceItem.Reference);
        Assert.Equal(3, referenceItem.Reference!.ReferenceTableId);
        Assert.Equal(4, referenceItem.Reference.ReferenceColumnId);
    }

    [Fact]
    public async Task GetDraftChangesAsync_OrdersPaginatesAndFiltersByDate()
    {
        await using var db = TestDbFactory.CreateContext();
        var (projectId, databaseId, userId) = SeedProjectWithDatabase(db);

        var sharedTime = DateTime.UtcNow.AddMinutes(-2);
        var first = new SchemaChange
        {
            DatabaseId = databaseId,
            UserId = userId,
            Scope = SchemaChangeScope.Draft,
            TargetType = SchemaChangeTargetType.Table,
            TargetKey = "table:1",
            Property = SchemaChangeProperty.Description,
            CreatedAtUtc = DateTime.UtcNow.AddMinutes(-3)
        };

        var second = new SchemaChange
        {
            DatabaseId = databaseId,
            UserId = userId,
            Scope = SchemaChangeScope.Draft,
            TargetType = SchemaChangeTargetType.Table,
            TargetKey = "table:1",
            Property = SchemaChangeProperty.DisplayName,
            CreatedAtUtc = sharedTime
        };

        var third = new SchemaChange
        {
            DatabaseId = databaseId,
            UserId = userId,
            Scope = SchemaChangeScope.Draft,
            TargetType = SchemaChangeTargetType.Table,
            TargetKey = "table:1",
            Property = SchemaChangeProperty.Description,
            CreatedAtUtc = sharedTime
        };

        db.SchemaChanges.AddRange(first, second, third);
        await db.SaveChangesAsync();

        var service = CreateSchemaRevisionService(db);
        var ordered = await service.GetDraftChangesAsync(
            projectId,
            databaseId,
            userId,
            50,
            0,
            "desc",
            null,
            null);

        var expectedFirstId = Math.Max(second.Id, third.Id);
        var expectedSecondId = Math.Min(second.Id, third.Id);

        Assert.Equal(3, ordered.Count);
        Assert.Equal(expectedFirstId, ordered[0].Id);
        Assert.Equal(expectedSecondId, ordered[1].Id);
        Assert.Equal(first.Id, ordered[2].Id);

        var paged = await service.GetDraftChangesAsync(
            projectId,
            databaseId,
            userId,
            1,
            1,
            "desc",
            null,
            null);

        Assert.Single(paged);
        Assert.Equal(expectedSecondId, paged[0].Id);

        var filtered = await service.GetDraftChangesAsync(
            projectId,
            databaseId,
            userId,
            50,
            0,
            "asc",
            sharedTime,
            sharedTime);

        Assert.Equal(2, filtered.Count);
        Assert.DoesNotContain(filtered, item => item.Id == first.Id);
    }

    private static SchemaRevisionService CreateSchemaRevisionService(AppDbContext db)
    {
        var accessGuard = new AccessGuard(db);
        var databaseService = new FakeDatabaseService();
        return new SchemaRevisionService(accessGuard, db, databaseService);
    }

    private static (long projectId, long databaseId, Guid userId) SeedProjectWithDatabase(AppDbContext db)
    {
        var projectId = 1L;
        var databaseId = 2L;
        var userId = Guid.NewGuid();

        db.Projects.Add(new Project { Id = projectId, Name = "Project", OrganizationId = 1 });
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
