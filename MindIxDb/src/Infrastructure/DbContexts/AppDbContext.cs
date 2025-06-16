using Microsoft.EntityFrameworkCore;

namespace mindixdb.Infrastructure.DbContexts;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    // Таблицы
    public DbSet<User> Users => Set<User>();
    // public DbSet<Organization> Organizations => Set<Organization>();
    // public DbSet<OrganizationMember> OrganizationMembers => Set<OrganizationMember>();
    // public DbSet<Project> Projects => Set<Project>();
    // public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();
    // public DbSet<Chat> Chats => Set<Chat>();
    // public DbSet<Message> Messages => Set<Message>();
    // public DbSet<SavedScript> SavedScripts => Set<SavedScript>();
    // public DbSet<Database> Databases => Set<Database>();
    // public DbSet<Table> Tables => Set<Table>();
    // public DbSet<Column> Columns => Set<Column>();
    // public DbSet<SharedChatAccess> SharedChatAccesses => Set<SharedChatAccess>();
    // public DbSet<ProjectSettings> ProjectSettings => Set<ProjectSettings>();

    // protected override void OnModelCreating(ModelBuilder modelBuilder)
    // {
    //     base.OnModelCreating(modelBuilder);
    //
    //     // составной ключ
    //     modelBuilder.Entity<OrganizationMember>()
    //         .HasKey(x => new { x.OrganizationId, x.UserId });
    //
    //     modelBuilder.Entity<ProjectMember>()
    //         .HasKey(x => new { x.ProjectId, x.UserId });
    //
    //     modelBuilder.Entity<SharedChatAccess>()
    //         .HasKey(x => new { x.ChatId, x.UserId });
    //
    // }
}