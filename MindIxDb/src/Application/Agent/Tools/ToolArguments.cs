using System.Text.Json;

namespace MindIxDb.Application.Agent.Tools;

/// <summary>
/// Разбор аргументов вызова тула.
///
/// Все ошибки — обычные исключения: ToolRegistry ловит их и превращает в
/// ToolOutcome.Fail, так что модель получает внятный текст и может исправиться,
/// а ход не падает.
/// </summary>
public static class ToolArguments
{
    public static JsonElement Parse(string argumentsJson)
    {
        if (string.IsNullOrWhiteSpace(argumentsJson))
            return JsonDocument.Parse("{}").RootElement.Clone();

        try
        {
            return JsonDocument.Parse(argumentsJson).RootElement.Clone();
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"аргументы не разобрались как JSON: {ex.Message}");
        }
    }

    public static string RequireString(JsonElement args, string name)
    {
        var value = OptionalString(args, name);

        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"обязательный аргумент '{name}' отсутствует или пуст");

        return value;
    }

    public static string? OptionalString(JsonElement args, string name) =>
        args.ValueKind == JsonValueKind.Object &&
        args.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    public static int OptionalInt(JsonElement args, string name, int fallback)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var value))
            return fallback;

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt32(out var parsed) => parsed,
            // Модели регулярно шлют числа строками — принимаем и это.
            JsonValueKind.String when int.TryParse(value.GetString(), out var parsed) => parsed,
            _ => fallback
        };
    }

    public static IReadOnlyList<string> RequireStringArray(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var value))
            throw new InvalidOperationException($"обязательный аргумент '{name}' отсутствует");

        // Допускаем и одиночную строку: модели часто передают её вместо массива из одного элемента.
        if (value.ValueKind == JsonValueKind.String)
        {
            var single = value.GetString();
            return string.IsNullOrWhiteSpace(single)
                ? throw new InvalidOperationException($"аргумент '{name}' пуст")
                : new[] { single };
        }

        if (value.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException($"аргумент '{name}' должен быть массивом строк");

        var items = value
            .EnumerateArray()
            .Where(element => element.ValueKind == JsonValueKind.String)
            .Select(element => element.GetString()!)
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .ToList();

        return items.Count == 0
            ? throw new InvalidOperationException($"аргумент '{name}' пуст")
            : items;
    }
}
