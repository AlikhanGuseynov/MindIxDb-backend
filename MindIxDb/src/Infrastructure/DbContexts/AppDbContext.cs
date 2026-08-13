using Microsoft.EntityFrameworkCore;
using MindixDb.Domain.Entities;
using MindIxDb.Domain.Entities;

namespace mindixdb.Infrastructure.DbContexts;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    // Таблицы
    public DbSet<User> Users => Set<User>();
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<OrganizationMember> OrganizationMembers => Set<OrganizationMember>();
    public DbSet<Project> Projects => Set<Project>();

    public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();

    public DbSet<Table> Tables { get; set; }

    public DbSet<Chat> Chats => Set<Chat>();
    public DbSet<ChatSummary> ChatSummaries => Set<ChatSummary>();
    public DbSet<AnalyticalMemoryItem> AnalyticalMemoryItems => Set<AnalyticalMemoryItem>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<SharedChatAccess> SharedChatAccesses => Set<SharedChatAccess>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PasswordResetCode> PasswordResetCodes => Set<PasswordResetCode>();
    public DbSet<EmailConfirmationCode> EmailConfirmationCodes => Set<EmailConfirmationCode>();

    public DbSet<Database> Databases => Set<Database>();
    public DbSet<MessageStep> MessageSteps { get; set; } = default!;
    public DbSet<MessagePart> MessageParts { get; set; } = default!;
    public DbSet<TableResult> TableResults => Set<TableResult>();
    public DbSet<AgentThreadItem> AgentThreadItems => Set<AgentThreadItem>();
    public DbSet<Board> Boards => Set<Board>();
    public DbSet<BoardWidget> BoardWidgets => Set<BoardWidget>();
    public DbSet<SavedScript> SavedScripts => Set<SavedScript>();
    public DbSet<SavedScriptShare> SavedScriptShares => Set<SavedScriptShare>();
    public DbSet<SavedScriptResult> SavedScriptResults => Set<SavedScriptResult>();
    public DbSet<SchemaChange> SchemaChanges => Set<SchemaChange>();
    public DbSet<SchemaPublishedVersion> SchemaPublishedVersions => Set<SchemaPublishedVersion>();
    public DbSet<SchemaEntityCheckpoint> SchemaEntityCheckpoints => Set<SchemaEntityCheckpoint>();
    public DbSet<SchemaFork> SchemaForks => Set<SchemaFork>();
    public DbSet<SchemaLayoutPublished> SchemaLayoutPublished => Set<SchemaLayoutPublished>();
    public DbSet<SchemaLayoutDraft> SchemaLayoutDrafts => Set<SchemaLayoutDraft>();
    public DbSet<IntegrationConnectSession> IntegrationConnectSessions => Set<IntegrationConnectSession>();
    public DbSet<IntegrationConnection> IntegrationConnections => Set<IntegrationConnection>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<SubscriptionRun> SubscriptionRuns => Set<SubscriptionRun>();
    public DbSet<TelegramConnection> TelegramConnections => Set<TelegramConnection>();

    // public DbSet<SavedScript> SavedScripts => Set<SavedScript>();
    // public DbSet<Table> Tables => Set<Table>();
    // public DbSet<Column> Columns => Set<Column>();
    // public DbSet<ProjectSettings> ProjectSettings => Set<ProjectSettings>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<OrganizationMember>()
            .HasKey(x => new { x.OrganizationId, x.UserId });


        modelBuilder.Entity<OrganizationMember>().HasOne(x => x.User)
            .WithMany(u => u.OrganizationMembers)
            .HasForeignKey(x => x.UserId);

        modelBuilder.Entity<OrganizationMember>().HasOne(x => x.Organization)
            .WithMany(o => o.Members)
            .HasForeignKey(x => x.OrganizationId);

        modelBuilder.Entity<OrganizationMember>()
            .HasOne(m => m.InvitedByUser)
            .WithMany()
            .HasForeignKey(m => m.InvitedBy)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Organization>()
            .HasOne(o => o.CreatedBy)
            .WithMany() // или .WithMany(u => u.CreatedOrganizations)
            .HasForeignKey(o => o.CreatedById)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<ProjectMember>()
            .HasKey(pm => new { pm.ProjectId, pm.UserId });

        modelBuilder.Entity<ProjectMember>()
            .HasOne(pm => pm.Project)
            .WithMany(p => p.ProjectMembers) // ← теперь указано свойство
            .HasForeignKey(pm => pm.ProjectId);

        modelBuilder.Entity<ProjectMember>()
            .HasOne(pm => pm.User)
            .WithMany() // можно без User.ProjectMembers, если оно тебе не нужно
            .HasForeignKey(pm => pm.UserId);

        modelBuilder.Entity<Project>()
            .Property(p => p.IsDeleted)
            .HasDefaultValue(false);

        modelBuilder.Entity<Project>()
            .HasQueryFilter(p => !p.IsDeleted);

        modelBuilder.Entity<ProjectMember>()
            .HasQueryFilter(pm => !pm.Project.IsDeleted);

        modelBuilder.Entity<Database>()
            .HasOne(d => d.Project)
            .WithMany() // Без Project.Databases
            .HasForeignKey(d => d.ProjectId)
            .OnDelete(DeleteBehavior.Cascade); // или Restrict, в зависимости от логики
        modelBuilder.Entity<Database>()
            .HasQueryFilter(d => !d.Project.IsDeleted);

        modelBuilder.Entity<Database>()
            .HasOne(d => d.CreatedBy)
            .WithMany() // Без User.CreatedDatabases
            .HasForeignKey(d => d.CreatedById)
            .OnDelete(DeleteBehavior.Restrict); // лучше не удалять базу при удалении User

        modelBuilder.Entity<Table>()
            .HasOne(t => t.Database)
            .WithMany(d => d.Tables)
            .HasForeignKey(t => t.DatabaseId);

        modelBuilder.Entity<Column>()
            .HasOne(c => c.Table)
            .WithMany(t => t.Columns)
            .HasForeignKey(c => c.TableId);
        modelBuilder.Entity<Chat>()
            .HasOne(c => c.Project)
            .WithMany()
            .HasForeignKey(c => c.ProjectId);
        modelBuilder.Entity<Chat>()
            .HasQueryFilter(c => !c.Project.IsDeleted);

        modelBuilder.Entity<Chat>()
            .HasOne(c => c.Database)
            .WithMany()
            .HasForeignKey(c => c.DatabaseId)
            .IsRequired(false);

        modelBuilder.Entity<Chat>()
            .HasOne(c => c.Owner)
            .WithMany()
            .HasForeignKey(c => c.OwnerId);

        modelBuilder.Entity<ChatSummary>(b =>
        {
            b.ToTable("chat_summaries");
            b.HasKey(x => x.ChatId);
            b.Property(x => x.SummaryText).IsRequired();
            b.Property(x => x.UpdatedAtUtc).IsRequired();
            b.HasOne(x => x.Chat)
                .WithOne()
                .HasForeignKey<ChatSummary>(x => x.ChatId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AgentThreadItem>(b =>
        {
            b.ToTable("agent_thread_items");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasMaxLength(64).ValueGeneratedNever();
            b.Property(x => x.Kind).HasMaxLength(32).IsRequired();
            b.Property(x => x.CallId).HasMaxLength(64);
            b.Property(x => x.ToolName).HasMaxLength(64);
            b.Property(x => x.Content).HasColumnType("text").IsRequired();
            // Индекс не уникальный: компакция сдвигает Order у многих строк сразу,
            // и уникальный нарушался бы в промежуточном состоянии.
            b.HasIndex(x => new { x.ChatId, x.Order });
            b.HasOne(x => x.Chat)
                .WithMany()
                .HasForeignKey(x => x.ChatId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AnalyticalMemoryItem>(b =>
        {
            b.ToTable("analytical_memory_items");
            b.HasKey(x => x.Id);
            b.Property(x => x.Scope).HasMaxLength(32).IsRequired();
            b.Property(x => x.Category).HasMaxLength(64).IsRequired();
            b.Property(x => x.Key).HasMaxLength(256).IsRequired();
            b.Property(x => x.Content).IsRequired();
            b.Property(x => x.ValueJson).HasColumnType("text");
            b.Property(x => x.SourceType).HasMaxLength(64).IsRequired();
            b.Property(x => x.SourceReference).HasMaxLength(256);
            b.Property(x => x.ValidationStatus).HasMaxLength(32).IsRequired();
            b.Property(x => x.ConfidenceLevel).HasMaxLength(32).IsRequired();
            b.Property(x => x.EvidenceIdsJson).HasColumnType("text");
            b.Property(x => x.TagsJson).HasColumnType("text");
            b.Property(x => x.RejectedReason).HasMaxLength(1000);
            b.HasIndex(x => new { x.ProjectId, x.DatabaseId, x.Category, x.Key });
            b.HasIndex(x => new { x.ProjectId, x.ValidationStatus });
            b.HasIndex(x => x.ExpiresAtUtc);
        });

        modelBuilder.Entity<SharedChatAccess>()
            .HasKey(x => new { x.ChatId, x.UserId });

        modelBuilder.Entity<SharedChatAccess>()
            .HasOne(x => x.Chat)
            .WithMany(x => x.SharedWith)
            .HasForeignKey(x => x.ChatId);

        modelBuilder.Entity<SharedChatAccess>()
            .HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId);

        modelBuilder.Entity<Message>()
            .HasOne(m => m.Chat)
            .WithMany(c => c.Messages)
            .HasForeignKey(m => m.ChatId);

        modelBuilder.Entity<Message>()
            .HasOne(m => m.Sender)
            .WithMany()
            .HasForeignKey(m => m.SenderId);

        modelBuilder.Entity<Message>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).ValueGeneratedNever();
        });

        modelBuilder.Entity<MessageStep>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.MessageId, x.StepId }).IsUnique();
            e.Property(x => x.StepId).HasMaxLength(64);
            e.Property(x => x.Type).HasMaxLength(64);
            e.Property(x => x.Status).HasMaxLength(32);
            e.HasOne(x => x.Message)
                .WithMany(m => m.Steps)
                .HasForeignKey(x => x.MessageId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MessagePart>(e =>
        {
            e.HasKey(x => x.Id);

            // Один и тот же Order не должен повторяться внутри одного Message
            e.HasIndex(x => new { x.MessageId, x.Order }).IsUnique();

            e.Property(x => x.Type).HasMaxLength(32).IsRequired();
            e.Property(x => x.PayloadJson).IsRequired();

            e.HasOne(x => x.Message)
                .WithMany(m => m.Parts)
                .HasForeignKey(x => x.MessageId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RefreshToken>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Token).IsUnique();
            e.HasOne<User>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PasswordResetCode>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.CodeHash).HasMaxLength(256).IsRequired();
            e.Property(x => x.RequestedIp).HasMaxLength(64);
            e.Property(x => x.RequestedUa).HasMaxLength(256);
            e.HasIndex(x => new { x.UserId, x.CodeHash });
            e.HasIndex(x => x.ExpiresAt);
            e.HasIndex(x => new { x.UserId, x.CreatedAt });
            e.HasOne<User>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<User>(b =>
        {
            b.Property(x => x.UpdatedAt).IsRequired();
            b.Property(x => x.Timezone).HasMaxLength(64);
            b.Property(x => x.Language).HasMaxLength(64);
            b.Property(x => x.UiTheme).HasMaxLength(64);
            b.Property(x => x.JobTitle).HasMaxLength(100);
            b.Property(x => x.Company).HasMaxLength(100);
            b.Property(x => x.Bio).HasMaxLength(500);
            b.Property(x => x.EmailConfirmed).HasDefaultValue(false);
        });

        modelBuilder.Entity<EmailConfirmationCode>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.CodeHash).HasMaxLength(256).IsRequired();
            e.Property(x => x.RequestedIp).HasMaxLength(64);
            e.Property(x => x.RequestedUa).HasMaxLength(256);
            e.HasIndex(x => new { x.UserId, x.CodeHash });
            e.HasIndex(x => x.ExpiresAt);
            e.HasIndex(x => new { x.UserId, x.CreatedAt });
            e.HasOne<User>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TableResult>(b =>
        {
            b.ToTable("table_results");

            b.HasKey(x => x.Id);

            b.Property(x => x.StepId).IsRequired();
            b.Property(x => x.ColumnsJson).IsRequired();
            b.Property(x => x.RowsJson).IsRequired();

            b.HasIndex(x => x.ChatId);
            b.HasIndex(x => x.MessageId);
            b.HasIndex(x => x.ProjectId);
        });

        modelBuilder.Entity<Board>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).IsRequired().HasMaxLength(200);
            b.Property(x => x.Description).HasMaxLength(1000);
            b.HasIndex(x => x.OrganizationId);
            b.HasIndex(x => x.PublicToken).IsUnique();
            b.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(x => x.OrganizationId)
                .OnDelete(DeleteBehavior.Cascade);
            b.HasMany(x => x.Widgets)
                .WithOne(w => w.Board)
                .HasForeignKey(w => w.BoardId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BoardWidget>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Title).HasMaxLength(200);
            b.Property(x => x.DataJson).HasColumnType("text");
            b.Property(x => x.TextHtml).HasColumnType("text");
            b.HasIndex(x => x.BoardId);
            b.HasIndex(x => x.IsPlaced);
        });

        modelBuilder.Entity<SavedScript>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).IsRequired().HasMaxLength(200);
            b.Property(x => x.Description).HasMaxLength(1000);
            b.Property(x => x.SqlText).IsRequired();
            b.Property(x => x.Tags).HasColumnType("text");

            b.HasIndex(x => new { x.OwnerUserId, x.ProjectId });
            b.HasIndex(x => x.Name);
            b.HasIndex(x => x.Description);
            b.HasIndex(x => new { x.ProjectId, x.Visibility });

            b.HasOne(x => x.OwnerUser)
                .WithMany()
                .HasForeignKey(x => x.OwnerUserId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.Project)
                .WithMany()
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(x => x.Database)
                .WithMany()
                .HasForeignKey(x => x.DatabaseId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<SavedScript>()
            .HasQueryFilter(s => !s.Project.IsDeleted);

        modelBuilder.Entity<SavedScriptShare>(b =>
        {
            b.HasKey(x => new { x.SavedScriptId, x.UserId });
            b.HasIndex(x => x.UserId);

            b.HasOne(x => x.SavedScript)
                .WithMany(x => x.SharedUsers)
                .HasForeignKey(x => x.SavedScriptId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SavedScriptResult>(b =>
        {
            b.ToTable("saved_script_results");

            b.HasKey(x => x.Id);
            b.Property(x => x.ColumnsJson).IsRequired();
            b.Property(x => x.RowsJson).IsRequired();

            b.HasIndex(x => x.SavedScriptId);
            b.HasIndex(x => x.ProjectId);
            b.HasIndex(x => x.DatabaseId);

            b.HasOne(x => x.SavedScript)
                .WithMany(x => x.Results)
                .HasForeignKey(x => x.SavedScriptId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SchemaChange>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.DatabaseId, x.UserId, x.Scope, x.IsPublished, x.IsCanceled, x.CreatedAtUtc });
            b.Property(x => x.TargetKey).IsRequired();
            b.Property(x => x.TableName).HasMaxLength(256);
            b.Property(x => x.ColumnName).HasMaxLength(256);
            b.Property(x => x.OldValueJson).HasColumnType("text");
            b.Property(x => x.NewValueJson).HasColumnType("text");
        });

        modelBuilder.Entity<SchemaPublishedVersion>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.DatabaseId, x.VersionNumber }).IsUnique();
            b.Property(x => x.Comment).HasMaxLength(500);
        });

        modelBuilder.Entity<SchemaEntityCheckpoint>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.DatabaseId, x.VersionNumber });
            b.Property(x => x.EntityType).HasMaxLength(32).IsRequired();
            b.Property(x => x.Field).HasMaxLength(64).IsRequired();
            b.Property(x => x.ValueJson).HasColumnType("text");
        });

        modelBuilder.Entity<SchemaFork>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.DatabaseId, x.UserId }).IsUnique();
        });

        modelBuilder.Entity<SchemaLayoutPublished>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => x.DatabaseId).IsUnique();
            b.Property(x => x.ViewportJson).HasColumnType("text").IsRequired();
            b.Property(x => x.NodesJson).HasColumnType("text").IsRequired();
        });

        modelBuilder.Entity<SchemaLayoutDraft>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.DatabaseId, x.UserId }).IsUnique();
            b.Property(x => x.ViewportJson).HasColumnType("text").IsRequired();
            b.Property(x => x.NodesJson).HasColumnType("text").IsRequired();
        });

        modelBuilder.Entity<IntegrationConnectSession>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(16).IsRequired();
            b.Property(x => x.MetadataJson).HasColumnType("text");
            b.HasIndex(x => new { x.Provider, x.Code }).IsUnique();
            b.HasIndex(x => new { x.ProjectId, x.CreatedByUserId });
        });

        modelBuilder.Entity<IntegrationConnection>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
            b.Property(x => x.TargetId).HasMaxLength(64).IsRequired();
            b.Property(x => x.TargetMetaJson).HasColumnType("text");
            b.Property(x => x.LastError).HasMaxLength(500);
            b.HasIndex(x => new { x.ProjectId, x.CreatedByUserId });
            b.HasIndex(x => new { x.ProjectId, x.CreatedByUserId, x.Provider, x.TargetId }).IsUnique();
        });
        modelBuilder.Entity<IntegrationConnection>()
            .HasQueryFilter(c => !c.Project.IsDeleted);

        modelBuilder.Entity<TelegramConnection>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).IsRequired().HasMaxLength(200);
            b.Property(x => x.BotToken).IsRequired().HasMaxLength(200);
            b.Property(x => x.ChatId).IsRequired().HasMaxLength(200);
            b.HasIndex(x => x.IntegrationConnectionId)
                .IsUnique()
                .HasFilter("\"IntegrationConnectionId\" IS NOT NULL");
            b.HasIndex(x => x.ProjectId);
            b.HasOne(x => x.Project)
                .WithMany()
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
            b.HasOne(x => x.IntegrationConnection)
                .WithMany()
                .HasForeignKey(x => x.IntegrationConnectionId)
                .OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<TelegramConnection>()
            .HasQueryFilter(c => !c.Project.IsDeleted);

        modelBuilder.Entity<Subscription>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).IsRequired().HasMaxLength(200);
            b.Property(x => x.SqlText).IsRequired();
            b.Property(x => x.Timezone).IsRequired().HasMaxLength(64);
            b.Property(x => x.LastResultHash).HasMaxLength(128);
            b.Property(x => x.LockedBy).HasMaxLength(128);
            b.HasIndex(x => x.ProjectId);
            b.HasIndex(x => new { x.IsEnabled, x.NextRunAtUtc });
            b.HasIndex(x => new { x.ProjectId, x.CreatedByUserId });

            b.HasOne(x => x.Project)
                .WithMany()
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(x => x.CreatedByUser)
                .WithMany()
                .HasForeignKey(x => x.CreatedByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.Database)
                .WithMany()
                .HasForeignKey(x => x.DatabaseId)
                .OnDelete(DeleteBehavior.Restrict);

            b.HasOne(x => x.TelegramConnection)
                .WithMany()
                .HasForeignKey(x => x.TelegramConnectionId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Subscription>()
            .HasQueryFilter(s => !s.Project.IsDeleted);

        modelBuilder.Entity<SubscriptionRun>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Error).HasMaxLength(2000);
            b.Property(x => x.ResultHash).HasMaxLength(128);
            b.HasIndex(x => new { x.SubscriptionId, x.StartedAtUtc });
            b.HasOne(x => x.Subscription)
                .WithMany(x => x.Runs)
                .HasForeignKey(x => x.SubscriptionId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
