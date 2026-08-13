using Microsoft.Extensions.Configuration;

namespace MindIxDb.Evals.Core;

/// <summary>
/// Конфигурация для eval-прогонов: ключи LLM-провайдеров и секция AgentRuntime.
/// Источники по возрастанию приоритета:
///   1) основной MindIxDb/appsettings.json (найденный вверх по дереву) — переиспользуем боевой ключ;
///   2) appsettings.evals.json (рядом со сборкой и в текущем каталоге) — локальные оверрайды;
///   3) переменные окружения (OpenAI__ApiKey, AgentRuntime__MaxIterations и т.п.) — высший приоритет.
/// </summary>
public static class EvalConfig
{
    public static IConfiguration Load(string? jsonPath = null)
    {
        var builder = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory);

        // 1) Основной конфиг проекта (содержит OpenAI:ApiKey и AgentRuntime).
        var mainAppSettings = FindMainAppSettings();
        if (mainAppSettings is not null)
            builder.AddJsonFile(mainAppSettings, optional: true, reloadOnChange: false);

        // 2) Локальные оверрайды для evals.
        var evalsPath = jsonPath ?? Path.Combine(AppContext.BaseDirectory, "appsettings.evals.json");
        builder.AddJsonFile(evalsPath, optional: true, reloadOnChange: false);
        builder.AddJsonFile("appsettings.evals.json", optional: true, reloadOnChange: false);

        // 3) Переменные окружения.
        builder.AddEnvironmentVariables();

        return builder.Build();
    }

    /// <summary>Есть ли хотя бы один ключ LLM — иначе реальные прогоны невозможны (тесты пропускаются).</summary>
    public static bool HasAnyAiKey(IConfiguration config)
        => !string.IsNullOrWhiteSpace(config["OpenAI:ApiKey"])
        || !string.IsNullOrWhiteSpace(config["Gemini:ApiKey"])
        || !string.IsNullOrWhiteSpace(config["DeepSeek:ApiKey"]);

    /// <summary>Идёт вверх от каталога сборки в поисках корня решения (MindIxDb.sln) и берёт MindIxDb/appsettings.json.</summary>
    private static string? FindMainAppSettings()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MindIxDb.sln")))
            {
                var candidate = Path.Combine(dir.FullName, "MindIxDb", "appsettings.json");
                return File.Exists(candidate) ? candidate : null;
            }
            dir = dir.Parent;
        }
        return null;
    }
}
