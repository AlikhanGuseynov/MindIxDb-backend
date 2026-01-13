using Microsoft.Extensions.DependencyInjection;
using mindixdb.Infrastructure.DbContexts;
using MindIxDb.Infrastructure.Repositories;
using Xunit;

public class ScriptServiceTests
{
    [Fact]
    public async Task CreateAsync_RejectsNonSelectSql()
    {
        await using var db = TestDbFactory.CreateContext();
        var userId = Guid.NewGuid();

        db.ProjectMembers.Add(new ProjectMember
        {
            ProjectId = 1,
            UserId = userId,
            Role = UserRole.Admin
        });

        db.Databases.Add(new Database
        {
            Id = 10,
            ProjectId = 1,
            Name = "Main",
            Type = DatabaseType.PostgreSql,
            Host = "localhost",
            Port = 5432,
            Username = "user",
            PasswordEncrypted = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("pass")),
            DatabaseName = "db",
            CreatedById = userId,
            CreatedAt = DateTime.UtcNow
        });

        await db.SaveChangesAsync();

        var hash = new HashIdEncoder();
        var repo = new ScriptRepository(db);
        var guard = new AccessGuard(db);
        var executorFactory = new SqlExecutorFactory(new ServiceCollection().BuildServiceProvider());
        var service = new ScriptService(repo, guard, hash, db, executorFactory);

        var dto = new CreateSavedScriptReqDto
        {
            DatabaseId = hash.Encode(10),
            SqlText = "DELETE FROM users",
            Name = "Bad",
            Visibility = SavedScriptVisibility.Private
        };

        await Assert.ThrowsAsync<CustomException>(() => service.CreateAsync(1, dto, userId));
    }

    [Fact]
    public async Task UpdateMetadataAsync_RequiresOwner()
    {
        await using var db = TestDbFactory.CreateContext();
        var ownerId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();

        db.ProjectMembers.Add(new ProjectMember
        {
            ProjectId = 2,
            UserId = ownerId,
            Role = UserRole.Admin
        });

        db.ProjectMembers.Add(new ProjectMember
        {
            ProjectId = 2,
            UserId = otherUserId,
            Role = UserRole.Admin
        });

        var script = new SavedScript
        {
            OwnerUserId = ownerId,
            ProjectId = 2,
            DatabaseId = 20,
            SqlText = "SELECT 1",
            Name = "Editable",
            Visibility = SavedScriptVisibility.Private
        };

        db.SavedScripts.Add(script);
        await db.SaveChangesAsync();

        var hash = new HashIdEncoder();
        var repo = new ScriptRepository(db);
        var guard = new AccessGuard(db);
        var executorFactory = new SqlExecutorFactory(new ServiceCollection().BuildServiceProvider());
        var service = new ScriptService(repo, guard, hash, db, executorFactory);

        var dto = new UpdateSavedScriptReqDto
        {
            Name = "Updated",
            Description = "Changed",
            Visibility = SavedScriptVisibility.Project
        };

        var exception = await Assert.ThrowsAsync<CustomException>(() => service.UpdateMetadataAsync(2, script.Id, dto, otherUserId));

        Assert.Contains(exception.Errors, error => error.Code == ErrorCode.Forbidden);
    }
}
