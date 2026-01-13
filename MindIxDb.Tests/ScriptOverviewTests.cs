using Microsoft.Extensions.DependencyInjection;
using mindixdb.Infrastructure.DbContexts;
using MindIxDb.Infrastructure.Repositories;
using Xunit;

public class ScriptOverviewTests
{
    [Fact]
    public async Task Overview_IncludesCreatedByMePrivateScripts()
    {
        await using var db = TestDbFactory.CreateContext();
        var userId = Guid.NewGuid();

        var project = new Project { Id = 1, Name = "Alpha", OrganizationId = 1 };
        db.Projects.Add(project);
        db.ProjectMembers.Add(new ProjectMember { ProjectId = project.Id, UserId = userId, Role = UserRole.Admin });

        db.SavedScripts.Add(new SavedScript
        {
            OwnerUserId = userId,
            ProjectId = project.Id,
            DatabaseId = 10,
            SqlText = "SELECT 1",
            Name = "My Private",
            Visibility = SavedScriptVisibility.Private,
            UpdatedAt = DateTime.UtcNow
        });

        await db.SaveChangesAsync();

        var result = await BuildService(db).GetOverviewAsync(userId, new GetScriptsOverviewReqDto());
        var group = Assert.Single(result.Projects);

        Assert.Contains(group.Personal.CreatedByMe, script => script.Name == "My Private");
    }

    [Fact]
    public async Task Overview_IncludesSharedWithMeScripts()
    {
        await using var db = TestDbFactory.CreateContext();
        var userId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();

        var project = new Project { Id = 2, Name = "Beta", OrganizationId = 2 };
        db.Projects.Add(project);
        db.ProjectMembers.Add(new ProjectMember { ProjectId = project.Id, UserId = userId, Role = UserRole.Admin });

        var script = new SavedScript
        {
            OwnerUserId = ownerId,
            ProjectId = project.Id,
            DatabaseId = 11,
            SqlText = "SELECT 1",
            Name = "Shared Script",
            Visibility = SavedScriptVisibility.SharedUsers,
            UpdatedAt = DateTime.UtcNow
        };

        db.SavedScripts.Add(script);
        db.SavedScriptShares.Add(new SavedScriptShare
        {
            SavedScript = script,
            UserId = userId,
            AccessLevel = SavedScriptAccessLevel.View
        });

        await db.SaveChangesAsync();

        var result = await BuildService(db).GetOverviewAsync(userId, new GetScriptsOverviewReqDto());
        var group = Assert.Single(result.Projects);

        Assert.Contains(group.Personal.SharedWithMe, item => item.Name == "Shared Script");
    }

    [Fact]
    public async Task Overview_IncludesProjectWideScripts()
    {
        await using var db = TestDbFactory.CreateContext();
        var userId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();

        var project = new Project { Id = 3, Name = "Gamma", OrganizationId = 3 };
        db.Projects.Add(project);
        db.ProjectMembers.Add(new ProjectMember { ProjectId = project.Id, UserId = userId, Role = UserRole.Admin });

        db.SavedScripts.Add(new SavedScript
        {
            OwnerUserId = ownerId,
            ProjectId = project.Id,
            DatabaseId = 12,
            SqlText = "SELECT 1",
            Name = "Project Wide",
            Visibility = SavedScriptVisibility.Project,
            UpdatedAt = DateTime.UtcNow
        });

        await db.SaveChangesAsync();

        var result = await BuildService(db).GetOverviewAsync(userId, new GetScriptsOverviewReqDto());
        var group = Assert.Single(result.Projects);

        Assert.Contains(group.ProjectWide, item => item.Name == "Project Wide");
    }

    [Fact]
    public async Task Overview_ExcludesScriptsFromProjectsWithoutMembership()
    {
        await using var db = TestDbFactory.CreateContext();
        var userId = Guid.NewGuid();

        var memberProject = new Project { Id = 4, Name = "Delta", OrganizationId = 4 };
        var otherProject = new Project { Id = 5, Name = "Epsilon", OrganizationId = 5 };
        db.Projects.AddRange(memberProject, otherProject);
        db.ProjectMembers.Add(new ProjectMember { ProjectId = memberProject.Id, UserId = userId, Role = UserRole.Admin });

        db.SavedScripts.Add(new SavedScript
        {
            OwnerUserId = Guid.NewGuid(),
            ProjectId = otherProject.Id,
            DatabaseId = 13,
            SqlText = "SELECT 1",
            Name = "Foreign Script",
            Visibility = SavedScriptVisibility.Project,
            UpdatedAt = DateTime.UtcNow
        });

        await db.SaveChangesAsync();

        var result = await BuildService(db).GetOverviewAsync(userId, new GetScriptsOverviewReqDto());

        Assert.DoesNotContain(result.Projects, group => group.Project.Name == "Epsilon");
    }

    private static ScriptService BuildService(AppDbContext db)
    {
        var hash = new HashIdEncoder();
        var repo = new ScriptRepository(db);
        var guard = new AccessGuard(db);
        var executorFactory = new SqlExecutorFactory(new ServiceCollection().BuildServiceProvider());
        return new ScriptService(repo, guard, hash, db, executorFactory);
    }
}
