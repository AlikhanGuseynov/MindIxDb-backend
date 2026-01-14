using MindIxDb.Domain.Entities;
using MindIxDb.Domain.Enums;
using mindixdb.Infrastructure.DbContexts;
using Xunit;

public class AccessGuardTests
{
    [Fact]
    public async Task CanViewScript_AllowsOwnerForPrivateScript()
    {
        await using var db = TestDbFactory.CreateContext();
        var ownerId = Guid.NewGuid();

        var script = new SavedScript
        {
            OwnerUserId = ownerId,
            ProjectId = 1,
            DatabaseId = 1,
            SqlText = "SELECT 1",
            Name = "OwnerOnly",
            Visibility = SavedScriptVisibility.Private
        };

        db.SavedScripts.Add(script);
        await db.SaveChangesAsync();

        var guard = new AccessGuard(db);
        var result = await guard.CanViewScript(ownerId, script);

        Assert.True(result);
    }

    [Fact]
    public async Task CanViewScript_AllowsProjectMemberWhenVisibilityIsProject()
    {
        await using var db = TestDbFactory.CreateContext();
        var userId = Guid.NewGuid();
        var projectId = 12L;

        db.ProjectMembers.Add(new ProjectMember
        {
            ProjectId = projectId,
            UserId = userId,
            Role = UserRole.Admin
        });

        var script = new SavedScript
        {
            OwnerUserId = Guid.NewGuid(),
            ProjectId = projectId,
            DatabaseId = 4,
            SqlText = "SELECT 1",
            Name = "ProjectVisible",
            Visibility = SavedScriptVisibility.Project
        };

        db.SavedScripts.Add(script);
        await db.SaveChangesAsync();

        var guard = new AccessGuard(db);
        var result = await guard.CanViewScript(userId, script);

        Assert.True(result);
    }

    [Fact]
    public async Task CanExecuteScript_RespectsSharedExecuteAccess()
    {
        await using var db = TestDbFactory.CreateContext();
        var userId = Guid.NewGuid();

        var script = new SavedScript
        {
            OwnerUserId = Guid.NewGuid(),
            ProjectId = 7,
            DatabaseId = 9,
            SqlText = "SELECT 1",
            Name = "Shared",
            Visibility = SavedScriptVisibility.SharedUsers
        };

        db.SavedScripts.Add(script);
        db.SavedScriptShares.Add(new SavedScriptShare
        {
            SavedScript = script,
            UserId = userId,
            AccessLevel = SavedScriptAccessLevel.Execute
        });

        await db.SaveChangesAsync();

        var guard = new AccessGuard(db);
        var result = await guard.CanExecuteScript(userId, script);

        Assert.True(result);
    }
}
