using System.Text.Json;

namespace MindIxDb.Evals.Core.Model;

/// <summary>Загрузка golden-сценариев из JSON-файлов.</summary>
public static class ScenarioLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static GoldenScenario LoadFile(string path)
    {
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<GoldenScenario>(json, Options)
               ?? throw new InvalidOperationException($"Не удалось разобрать сценарий: {path}");
    }

    public static List<GoldenScenario> LoadDirectory(string directory)
    {
        if (!Directory.Exists(directory))
            throw new DirectoryNotFoundException($"Каталог сценариев не найден: {directory}");

        return Directory
            .EnumerateFiles(directory, "*.json", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .Select(LoadFile)
            .ToList();
    }

    /// <summary>Каталог scenarios рядом с собранной сборкой (CopyToOutputDirectory).</summary>
    public static string DefaultDirectory => Path.Combine(AppContext.BaseDirectory, "scenarios");
}
