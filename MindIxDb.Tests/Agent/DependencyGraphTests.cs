using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using mindixdb.Infrastructure.DbContexts;
using MindIxDb.Api.Extensions;
using MindIxDb.Application.Agent;
using MindIxDb.Application.Agent.Context;
using MindIxDb.Application.Agent.Model;
using MindIxDb.Application.Agent.Protocol;
using MindIxDb.Application.Agent.Tools;
using MindIxDb.Application.Interfaces;
using MindIxDb.Evals.Core.Harness;
using MindIxDb.Infrastructure.Observability;

namespace MindIxDb.Tests.Agent;

/// <summary>
/// Проверка, что контейнер действительно собирает агента.
///
/// Нужна потому, что ASP.NET Core резолвит scoped-сервисы лениво: приложение
/// стартует и молчит, а нехватка регистрации всплывает только когда придёт
/// первое сообщение в чат. Здесь граф собирается целиком, без БД и без сети.
/// </summary>
public class DependencyGraphTests
{
    [Fact]
    public void Turn_runner_and_all_tools_resolve()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();

        var runner = scope.ServiceProvider.GetRequiredService<TurnRunner>();
        Assert.NotNull(runner);

        scope.ServiceProvider.GetRequiredService<IModelClient>();
        scope.ServiceProvider.GetRequiredService<ISchemaCatalog>();
        scope.ServiceProvider.GetRequiredService<IThreadStore>();
        scope.ServiceProvider.GetRequiredService<ISystemPromptBuilder>();
        scope.ServiceProvider.GetRequiredService<IHistoryCompactor>();
        scope.ServiceProvider.GetRequiredService<IAgentEventSink>();
        scope.ServiceProvider.GetRequiredService<TurnArtifactStore>();

        // Резолвится из фоновой области видимости, где промах регистрации виден
        // только в логе предупреждением — то есть на практике не виден вовсе.
        scope.ServiceProvider.GetRequiredService<IChatTitleService>();
    }

    /// <summary>
    /// Тулы попадают в промпт через ToolRegistry: если один не зарегистрирован,
    /// модель просто никогда о нём не узнает — без единой ошибки.
    /// </summary>
    [Fact]
    public void All_seven_tools_are_advertised_with_valid_schemas()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();

        var registry = scope.ServiceProvider.GetRequiredService<ToolRegistry>();
        var names = registry.Specs.Select(spec => spec.Name).OrderBy(name => name).ToArray();

        Assert.Equal(
            new[]
            {
                "build_chart", "describe_tables", "execute_sql",
                "recall", "remember", "sample_rows", "search_columns"
            },
            names);

        foreach (var spec in registry.Specs)
        {
            Assert.False(string.IsNullOrWhiteSpace(spec.Description), $"{spec.Name}: пустое описание");

            // Схема уходит провайдеру как JSON-объект; кривая — отказ всего запроса.
            using var schema = System.Text.Json.JsonDocument.Parse(spec.ParametersJsonSchema);
            Assert.Equal("object", schema.RootElement.GetProperty("type").GetString());
        }
    }

    [Fact]
    public async Task Unknown_tool_returns_failure_instead_of_throwing()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();

        var registry = scope.ServiceProvider.GetRequiredService<ToolRegistry>();
        var context = new AgentTurnContext
        {
            ChatId = 1,
            MessageId = Guid.NewGuid(),
            ProjectId = 1,
            DatabaseId = 1,
            UserId = Guid.Empty
        };

        var outcome = await registry.InvokeAsync(
            "no_such_tool",
            new ToolInvocation("call-1", "{}", context));

        Assert.False(outcome.Success);
        Assert.Contains("no_such_tool", outcome.ModelVisibleContent);
    }

    private static ServiceProvider BuildProvider()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OpenAI:ApiKey"] = "test-key",
                ["DeepSeek:ApiKey"] = "test-key",
                ["System:BotUserId"] = Guid.Empty.ToString(),
                ["AgentRuntime:Provider"] = "openai",
                ["AgentRuntime:Model"] = "test-model"
            })
            .Build();

        var services = new ServiceCollection();

        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddHttpClient();
        services.AddSignalR();
        services.AddSingleton<IWebHostEnvironment>(new EvalHostEnvironment());
        services.AddOptions<LangfuseOptions>();
        services.AddSingleton<LangfuseTracing>();
        services.AddDbContext<AppDbContext>(options =>
            options.UseInMemoryDatabase("mindixdb-di-tests"));

        services.AddApplicationServices();

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true
        });
    }
}
