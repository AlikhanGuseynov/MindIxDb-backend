using MindIxDb.Application.Agent;
using MindIxDb.Application.Agent.Context;
using MindIxDb.Application.Agent.Model;
using MindIxDb.Application.Agent.Protocol;
using MindIxDb.Application.Agent.Tools;
using MindIxDb.Application.Agent.Tools.Handlers;
using MindIxDb.Application.Interfaces;
using MindIxDb.Application.Mappings;
using MindIxDb.Application.Orchestration;
using MindIxDb.Application.Services;
using MindIxDb.Infrastructure.AI;
using MindIxDb.Infrastructure.Repositories;
using mindixdb.Infrastructure.SqlEngines;
using MindIxDb.Infrastructure.SqlEngines;
using mindixdb.Infrastructure.Subscriptions;
using Microsoft.Extensions.Options;
using System.Net.Http.Headers;

namespace MindIxDb.Api.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        // Репозитории
        services.AddScoped(typeof(IGenericRepository<>), typeof(GenericRepository<>));

        // Сервисы
        services.AddScoped<IOrganizationService, OrganizationService>();
        services.AddScoped<IAccessGuard, AccessGuard>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<ITokenService, TokenService>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<IPasswordResetCodeRepository, PasswordResetCodeRepository>();
        services.AddScoped<IEmailConfirmationCodeRepository, EmailConfirmationCodeRepository>();
        services.AddScoped<IUserService, UserService>();
        services.AddScoped<IProjectService, ProjectService>();
        services.AddScoped<IProjectRepository, ProjectRepository>();
        services.AddScoped<IProfileService, ProfileService>();
        services.AddScoped<ISchemaReaderFactory, SchemaReaderFactory>();
        services.AddScoped<PostgresSchemaReader>();
        services.AddScoped<ITableRepository, TableRepository>();
        services.AddScoped<IColumnRepository, ColumnRepository>();
        services.AddScoped<IDatabaseService, DatabaseService>();
        services.AddScoped<ISchemaRevisionService, SchemaRevisionService>();
        services.AddScoped<IChatService, ChatService>();
        services.AddScoped<IMessageService, MessageService>();
        services.AddScoped<IChatMessageProcessor, ChatMessageProcessor>();
        services.AddScoped<IChatTitleService, ChatTitleService>();
        services.AddScoped<IScriptService, ScriptService>();
        services.AddScoped<IScriptRepository, ScriptRepository>();
        services.AddScoped<IBoardService, BoardService>();
        services.AddScoped<IBoardWidgetService, BoardWidgetService>();
        services.AddScoped<IIntegrationsService, IntegrationsService>();
        services.AddScoped<ITelegramConnectionBridge, TelegramConnectionBridge>();
        services.AddScoped<ITelegramConnectionService, TelegramConnectionService>();
        services.AddScoped<ITelegramWebhookHandler, TelegramWebhookHandler>();
        services.AddScoped<ITelegramProviderClient, TelegramProviderClient>();
        services.AddScoped<SqlExecutorFactory>();
        services.AddScoped<ISubscriptionService, SubscriptionService>();
        services.AddScoped<ISubscriptionRunner, SubscriptionRunner>();
        services.AddScoped<ISubscriptionClaimService, SubscriptionClaimService>();
        services.AddScoped<ISubscriptionScheduleCalculator, SubscriptionScheduleCalculator>();
        services.AddScoped<ISubscriptionQueryExecutor, SubscriptionQueryExecutor>();
        services.AddSingleton<CsvExporter>();
        services.AddHttpClient<ITelegramSender, TelegramSender>();

        // Утилиты
        services.AddSingleton<IHashIdEncoder, HashIdEncoder>();
        services.AddAutoMapper(typeof(ProjectMappingProfile));
        services.AddHttpContextAccessor();
        services.AddMemoryCache();
        services.AddScoped<IAiProviderFactory, AiProviderFactory>();
        services.AddOptions<AgentRuntimeOptions>()
            .Configure<IConfiguration>((options, configuration) =>
            {
                configuration.GetSection("AgentRuntime").Bind(options);
            });

        services.AddTransient<ISqlExecutor, SqlExecutor>();
        services.AddScoped<PostgresExecutor>();
        services.AddScoped<MySqlExecutor>();
        services.AddSingleton<IConnectionStringBuilderFactory, ConnectionStringBuilderFactory>();
        services.AddSingleton<IPasswordEncryptor, PasswordEncryptor>();
        services.AddTransient<PostgresConnectionStringBuilder>();
        services.AddTransient<PostgresQueryEngine>();

        services.AddScoped<IAnalyticalMemoryService, AnalyticalMemoryService>();

        // --- Агент: history-driven цикл ---
        services.AddScoped<IModelClient, ChatCompletionsModelClient>();
        services.AddScoped<ISchemaCatalog, SchemaCatalog>();
        services.AddScoped<IThreadStore, ThreadStore>();
        services.AddScoped<ISystemPromptBuilder, SystemPromptBuilder>();
        services.AddScoped<IHistoryCompactor, HistoryCompactor>();
        services.AddScoped<IAgentEventSink, SignalRAgentEventSink>();
        // Живёт один ход: связывает build_chart с результатом конкретного execute_sql.
        services.AddScoped<TurnArtifactStore>();

        services.AddScoped<IAgentTool, DescribeTablesTool>();
        services.AddScoped<IAgentTool, SearchColumnsTool>();
        services.AddScoped<IAgentTool, SampleRowsTool>();
        services.AddScoped<IAgentTool, ExecuteSqlTool>();
        services.AddScoped<IAgentTool, BuildChartTool>();
        services.AddScoped<IAgentTool, RecallTool>();
        services.AddScoped<IAgentTool, RememberTool>();

        services.AddScoped<ToolRegistry>();
        services.AddScoped<TurnRunner>();

        services.AddOptions<ResendOptions>()
            .Configure<IConfiguration>((options, configuration) =>
            {
                configuration.GetSection("Email:Resend").Bind(options);
                if (string.IsNullOrWhiteSpace(options.BaseUrl)) options.BaseUrl = "https://api.resend.com";
            });
        services.AddHttpClient<ResendEmailSender>((sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<ResendOptions>>().Value;
            var baseUrl = string.IsNullOrWhiteSpace(options.BaseUrl) ? "https://api.resend.com" : options.BaseUrl;
            client.BaseAddress = new Uri($"{baseUrl.TrimEnd('/')}/");
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        });
        services.AddScoped<IEmailSender>(sp => sp.GetRequiredService<ResendEmailSender>());
        services.AddSingleton<IEmailTemplateRenderer, EmailTemplateRenderer>();
        services.AddSingleton<IEmailTemplateProvider, FileEmailTemplateProvider>();
        services.AddScoped<AuthEmailService>();

        return services;
    }
}
