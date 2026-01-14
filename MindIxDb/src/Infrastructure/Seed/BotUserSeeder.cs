using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;

public static class BotUserSeeder
{
    public static async Task EnsureBotUserExistsAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var config = scope.ServiceProvider.GetRequiredService<IConfiguration>();

        var botId = Guid.Parse(config["System:BotUserId"]!);

        var exists = await db.Users.AnyAsync(u => u.Id == botId);
        if (!exists)
        {
            db.Users.Add(new User
            {
                Id = botId,
                Name = "Mindix Assistant",
                Email = "bot@mindixdb.ai",
                PasswordHash = "",
                AvatarUrl = null,
                Surname = "Bot",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });

            await db.SaveChangesAsync();
        }
    }
}
