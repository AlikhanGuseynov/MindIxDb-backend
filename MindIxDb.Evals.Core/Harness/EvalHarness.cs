using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.Hosting;
using mindixdb.Infrastructure.DbContexts;
using MindIxDb.Api.Extensions;
using MindIxDb.Application.Orchestration;
using MindIxDb.Infrastructure.Observability;
using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Evals.Core.Harness;

/// <summary>
/// Headless-запуск аналитического агента вне SignalR.
/// Переиспользует боевой DI-граф (AddApplicationServices) и подменяет только доступ к данным:
///  - ISqlExecutor   -> EvalSqlExecutor (SQLite сценария);
///  - IPromptBuilder -> EvalPromptBuilder (схема сценария + intro варианта).
/// AppDbContext = InMemory, IHubContext = реальный (через AddSignalR, шлёт «в никуда»).
/// </summary>
public sealed class EvalHarness : IDisposable
{
    private readonly ServiceProvider _root;
    private readonly AgentRuntimeOptions _runtimeOptions;
    private readonly AgentRuntimeOptions _runtimeDefaults;

    public EvalHarness(IConfiguration configuration)
    {
        var services = new ServiceCollection();

        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddHttpClient();
        services.AddSignalR();
        services.AddSingleton<IWebHostEnvironment>(new EvalHostEnvironment());
        services.AddOptions<LangfuseOptions>();
        services.AddSingleton<LangfuseTracing>();
        var langfuseExport = EvalTelemetry.AddLangfuseExport(services, configuration, "MindIxDb.Evals");

        services.AddDbContext<AppDbContext>(options =>
            options.UseInMemoryDatabase("mindixdb-evals"));

        // Боевой граф агента (planner / sqlgen / interpreter / observer / handlers — настоящие LLM).
        services.AddApplicationServices();

        // --- Подмена доступа к данным ---
        services.AddScoped<PromptBuilder>();                       // конкретный, чтобы декоратор мог его обернуть
        services.RemoveAll<IPromptBuilder>();
        services.AddScoped<IPromptBuilder, EvalPromptBuilder>();

        services.RemoveAll<ISqlExecutor>();
        services.AddScoped<ISqlExecutor, EvalSqlExecutor>();

        services.AddScoped<EvalRunContext>();

        _root = services.BuildServiceProvider();

        // Без generic-хоста TracerProvider не стартует сам — форсируем, чтобы слушатель ActivitySource подключился.
        if (langfuseExport)
            _ = _root.GetService(typeof(OpenTelemetry.Trace.TracerProvider));

        // Singleton-инстанс опций, который читает оркестратор. Мутируем его перед каждым прогоном.
        _runtimeOptions = _root.GetRequiredService<
            Microsoft.Extensions.Options.IOptions<AgentRuntimeOptions>>().Value;
        _runtimeOptions.UseAgent = true;
        _runtimeOptions.EnableAutonomousAnalyst = true;
        _runtimeOptions.EnableAnalyticalMemory = false;   // память отключаем — изолируем прогоны

        _runtimeDefaults = new AgentRuntimeOptions
        {
            MaxIterations = _runtimeOptions.MaxIterations,
            MinConfidenceToFinish = _runtimeOptions.MinConfidenceToFinish,
            Mode = _runtimeOptions.Mode
        };
    }

    public async Task<AgentRunRecord> RunAsync(
        GoldenScenario scenario,
        PromptVariant variant,
        CancellationToken ct = default)
    {
        ApplyRuntimeOverrides(scenario.Runtime);

        using var connection = ScenarioSqliteSeeder.Seed(scenario);
        await using var scope = _root.CreateAsyncScope();

        var run = scope.ServiceProvider.GetRequiredService<EvalRunContext>();
        run.Scenario = scenario;
        run.Variant = variant;
        run.Connection = connection;

        var context = new AgentExecutionContext
        {
            ChatId = 1,
            MessageId = Guid.NewGuid(),
            ProjectId = 1,
            DatabaseId = 1,
            UserId = Guid.NewGuid(),
            UserInput = scenario.Question,
            DefaultRowLimit = 200
        };

        var orchestrator = scope.ServiceProvider.GetRequiredService<IAgentOrchestrator>();

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var outcome = await orchestrator.RunAsync(context, ct);
            stopwatch.Stop();

            return new AgentRunRecord
            {
                ScenarioId = scenario.Id,
                VariantId = variant.Id,
                Outcome = outcome,
                Context = context,
                Duration = stopwatch.Elapsed
            };
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            return new AgentRunRecord
            {
                ScenarioId = scenario.Id,
                VariantId = variant.Id,
                Outcome = new AgentRunOutcome(false, context.FinalAnswer, ex.Message),
                Context = context,
                Error = ex.ToString(),
                Duration = stopwatch.Elapsed
            };
        }
    }

    /// <summary>
    /// Вызов LLM через боевую абстракцию проекта — используется циклом улучшения (improver).
    /// Переиспользует тот же сконфигурированный граф/ключи, что и агент.
    /// </summary>
    public async Task<string> GenerateWithModelAsync(AiModel model, string prompt, CancellationToken ct = default)
    {
        await using var scope = _root.CreateAsyncScope();
        var provider = scope.ServiceProvider.GetRequiredService<IAiProviderFactory>().GetProvider(model);
        return await provider.GenerateAnswerAsync(prompt, ct);
    }

    /// <summary>Оригинальный intro агента (PromptBuilder.BuildIntro) — стартовая точка цикла улучшения.</summary>
    public string GetBaselineIntro()
    {
        using var scope = _root.CreateScope();
        return scope.ServiceProvider.GetRequiredService<PromptBuilder>().BuildIntro();
    }

    private void ApplyRuntimeOverrides(AgentRuntimeOverrides? overrides)
    {
        _runtimeOptions.MaxIterations = overrides?.MaxIterations ?? _runtimeDefaults.MaxIterations;
        _runtimeOptions.MinConfidenceToFinish = overrides?.MinConfidenceToFinish ?? _runtimeDefaults.MinConfidenceToFinish;
        _runtimeOptions.Mode = overrides?.Mode ?? _runtimeDefaults.Mode;
    }

    public void Dispose() => _root.Dispose();
}
