using MindIxDb.Application.Interfaces;
using MindIxDb.Application.Mappings;
using MindIxDb.Application.Orchestration;
using MindIxDb.Application.Services;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Core;
using MindixDb.Application.Agents.Tools.ProjectContext;
using MindixDb.Application.Agents.Tools.Response;
using MindixDb.Application.Agents.Tools.Sql;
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
        services.AddScoped<IPromptBuilder, PromptBuilder>();
        services.AddScoped<IChatSummaryService, ChatSummaryService>();

        services.AddTransient<ISqlExecutor, SqlExecutor>();
        services.AddScoped<PostgresExecutor>();
        services.AddScoped<MySqlExecutor>();
        services.AddSingleton<IConnectionStringBuilderFactory, ConnectionStringBuilderFactory>();
        services.AddSingleton<IPasswordEncryptor, PasswordEncryptor>();
        services.AddTransient<PostgresConnectionStringBuilder>();
        services.AddTransient<PostgresQueryEngine>();

        services.AddScoped<IActionHandler, ExecuteSqlHandler>();
        services.AddScoped<IActionHandler, ExplainHandler>();
        services.AddScoped<IActionHandler, SummarizeHandler>();
        services.AddScoped<IActionHandler, AnswerHandler>();
        services.AddScoped<IActionHandler, BuildChartHandler>();

        services.AddScoped<AgentToolRegistry>();
        services.AddScoped<IAgentToolExecutor, AgentToolExecutor>();
        services.AddScoped<IAgentObservabilityService, AgentObservabilityService>();
        services.AddScoped<IAgentRuntimeSafetyPolicy, AgentRuntimeSafetyPolicy>();
        services.AddScoped<IAgentToolDescriptorProvider, AgentToolDescriptorProvider>();
        services.AddScoped<IAgentOrchestrator, AgentOrchestrator>();
        services.AddScoped<IAgentExecutionPlanValidator, AgentExecutionPlanValidator>();
        services.AddScoped<RuleBasedAgentPlanner>();
        services.AddScoped<IAgentPlanningPromptBuilder, AgentPlanningPromptBuilder>();
        services.AddScoped<ILlmAgentPlanner, LlmAgentPlanner>();
        services.AddScoped<IAgentPlanner, AgentPlanner>();
        services.AddScoped<IAgentProjectContextService, AgentProjectContextService>();
        services.AddScoped<IAgentSqlGenerationService, AgentSqlGenerationService>();
        services.AddScoped<IAgentSqlValidationService, AgentSqlValidationService>();
        services.AddScoped<IAgentSqlExecutionService, AgentSqlExecutionService>();
        services.AddScoped<IAgentResponseBuilder, AgentResponseBuilder>();
        services.AddScoped<AgentAnswerPromptBuilder>();
        services.AddScoped<IAgentAnswerGenerator, LlmAgentAnswerGenerator>();
        services.AddScoped<IChatAgent, ChatAgent>();
        services.AddScoped<IChatAgentAppService, ChatAgentAppService>();

        services.AddScoped<IAgentTool, DetectIntentTool>();
        services.AddScoped<IAgentTool, FindSchemaContextTool>();
        services.AddScoped<IAgentTool, GenerateSqlTool>();
        services.AddScoped<IAgentTool, ValidateSqlTool>();
        services.AddScoped<IAgentTool, ExecuteSqlTool>();
        services.AddScoped<IAgentTool, SummarizeResultTool>();

        services.AddScoped<IAgentRuntimeProbe, AgentRuntimeProbe>();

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
