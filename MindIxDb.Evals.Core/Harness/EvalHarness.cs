using System.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using mindixdb.Infrastructure.DbContexts;
using MindIxDb.Api.Extensions;
using MindIxDb.Application.Agent;
using MindIxDb.Application.Agent.Context;
using MindIxDb.Application.Agent.Protocol;
using MindIxDb.Application.Agent.Tools;
using MindIxDb.Application.Interfaces;
using MindIxDb.Evals.Core.Model;
using MindIxDb.Infrastructure.Observability;

namespace MindIxDb.Evals.Core.Harness;

/// <summary>
/// Headless-запуск агента на воспроизводимых данных, вне SignalR и вне живой БД.
///
/// Переиспользует боевой DI-граф (AddApplicationServices), подменяя ровно три вещи:
///  - ISqlExecutor    -> EvalSqlExecutor    (SQLite сценария);
///  - ISchemaCatalog  -> EvalSchemaCatalog  (схема сценария);
///  - IAgentEventSink -> NullAgentEventSink (некому слушать).
/// Всё остальное — настоящее: тот же цикл, те же тулы, та же модель.
/// </summary>
public sealed class EvalHarness : IDisposable
{
    private readonly ServiceProvider _root;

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

        services.AddApplicationServices();

        // --- Подмена доступа к данным ---
        services.RemoveAll<ISqlExecutor>();
        services.AddScoped<ISqlExecutor, EvalSqlExecutor>();

        services.RemoveAll<ISchemaCatalog>();
        services.AddScoped<ISchemaCatalog, EvalSchemaCatalog>();

        services.RemoveAll<IAgentEventSink>();
        services.AddScoped<IAgentEventSink, NullAgentEventSink>();

        services.AddScoped<EvalRunContext>();

        _root = services.BuildServiceProvider();

        // Без generic-хоста TracerProvider не стартует сам.
        if (langfuseExport)
            _ = _root.GetService(typeof(OpenTelemetry.Trace.TracerProvider));

        var runtime = _root
            .GetRequiredService<Microsoft.Extensions.Options.IOptions<AgentRuntimeOptions>>().Value;
        runtime.Mode = "history";
        runtime.EnableAnalyticalMemory = false;   // память отключаем — изолируем прогоны
    }

    /// <summary>Один вопрос на чистой истории.</summary>
    public async Task<AgentRunRecord> RunAsync(
        GoldenScenario scenario,
        PromptVariant variant,
        CancellationToken ct = default)
    {
        var records = await RunConversationAsync(scenario, new[] { scenario.Question }, variant, ct);
        return records[0];
    }

    /// <summary>
    /// Несколько вопросов подряд на ОДНОЙ истории.
    ///
    /// Это новая возможность: прежний движок не имел межходового состояния, поэтому
    /// многоходовые цепочки приходилось гонять против живой базы. Теперь они
    /// проверяются офлайн, на засеянном SQLite.
    /// </summary>
    public async Task<IReadOnlyList<AgentRunRecord>> RunConversationAsync(
        GoldenScenario scenario,
        IReadOnlyList<string> questions,
        PromptVariant variant,
        CancellationToken ct = default)
    {
        using var connection = ScenarioSqliteSeeder.Seed(scenario);
        await using var scope = _root.CreateAsyncScope();

        var run = scope.ServiceProvider.GetRequiredService<EvalRunContext>();
        run.Scenario = scenario;
        run.Variant = variant;
        run.Connection = connection;

        var runner = scope.ServiceProvider.GetRequiredService<TurnRunner>();
        var history = new ConversationHistory();
        var records = new List<AgentRunRecord>(questions.Count);

        foreach (var question in questions)
        {
            var context = new AgentTurnContext
            {
                ChatId = 1,
                MessageId = Guid.NewGuid(),
                ProjectId = 1,
                DatabaseId = 1,
                UserId = Guid.Empty,
                DefaultRowLimit = 200,
                MaxIterations = scenario.Runtime?.MaxIterations ?? 12
            };

            var stopwatch = Stopwatch.StartNew();
            TurnResult result;
            string? error = null;

            try
            {
                result = await runner.RunAsync(question, history, context, ct);
            }
            catch (Exception ex)
            {
                result = TurnResult.Failed(ex.Message, 0, "Exception");
                error = ex.ToString();
            }

            stopwatch.Stop();

            records.Add(new AgentRunRecord
            {
                ScenarioId = scenario.Id,
                VariantId = variant.Id,
                Result = result,
                History = history.Snapshot(),
                Error = error,
                Duration = stopwatch.Elapsed
            });
        }

        return records;
    }

    /// <summary>Прямой вызов модели — для ручных проверок и LLM-судьи.</summary>
    public async Task<string> GenerateWithModelAsync(AiModel model, string prompt, CancellationToken ct = default)
    {
        await using var scope = _root.CreateAsyncScope();
        var provider = scope.ServiceProvider.GetRequiredService<IAiProviderFactory>().GetProvider(model);
        return await provider.GenerateAnswerAsync(prompt, ct);
    }

    public void Dispose() => _root.Dispose();
}
