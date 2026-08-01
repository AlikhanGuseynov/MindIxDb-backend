using System.Text;
using System.Text.Json;
using MindIxDb.Application.Agent.Protocol;
using MindIxDb.Application.Agent.Tools;

namespace MindIxDb.Application.Agent.Model;

/// <summary>
/// Перевод истории и спек тулов в формат Chat Completions.
///
/// Вынесено из клиента отдельно и намеренно без ввода-вывода: это чистая
/// трансляция протокола, и именно здесь живут два правила, нарушение которых
/// проявляется отказом провайдера, а не понятной ошибкой.
/// </summary>
public static class ChatCompletionsMapper
{
    /// <summary>
    /// Разворачивает историю в массив messages.
    ///
    /// Правило, которое легко нарушить: идущие подряд ToolCallItem обязаны
    /// схлопнуться в ОДНО assistant-сообщение с массивом tool_calls. Отданные
    /// по отдельности, они будут отвергнуты.
    /// </summary>
    public static List<object> BuildMessages(string systemPrompt, IReadOnlyList<ThreadItem> history)
    {
        var messages = new List<object>
        {
            new { role = "system", content = systemPrompt }
        };

        var index = 0;

        while (index < history.Count)
        {
            switch (history[index])
            {
                case UserMessageItem user:
                    messages.Add(new { role = "user", content = user.Text });
                    index++;
                    break;

                case AssistantMessageItem assistant:
                    messages.Add(new { role = "assistant", content = assistant.Text });
                    index++;
                    break;

                case CompactionItem compaction:
                    messages.Add(new
                    {
                        role = "system",
                        content = "Сводка предыдущей части работы:\n" + compaction.Summary
                    });
                    index++;
                    break;

                case ToolCallItem:
                {
                    var calls = new List<object>();

                    while (index < history.Count && history[index] is ToolCallItem call)
                    {
                        calls.Add(new
                        {
                            id = call.CallId,
                            type = "function",
                            function = new
                            {
                                name = call.ToolName,
                                arguments = string.IsNullOrWhiteSpace(call.ArgumentsJson) ? "{}" : call.ArgumentsJson
                            }
                        });
                        index++;
                    }

                    messages.Add(new { role = "assistant", content = (string?)null, tool_calls = calls });
                    break;
                }

                case ToolResultItem result:
                    messages.Add(new { role = "tool", tool_call_id = result.CallId, content = result.Content });
                    index++;
                    break;

                default:
                    index++;
                    break;
            }
        }

        return messages;
    }

    public static List<object> BuildTools(IReadOnlyList<ToolSpec> tools)
    {
        var result = new List<object>(tools.Count);

        foreach (var tool in tools)
        {
            // Схема вставляется как JSON, а не как строка, иначе провайдер её не разберёт.
            using var schema = JsonDocument.Parse(tool.ParametersJsonSchema);

            result.Add(new
            {
                type = "function",
                function = new
                {
                    name = tool.Name,
                    description = tool.Description,
                    parameters = schema.RootElement.Clone()
                }
            });
        }

        return result;
    }
}

/// <summary>
/// Сборка вызовов тулов из дельт стрима.
///
/// Провайдер шлёт аргументы фрагментами, привязанными к index, причём id и name
/// приходят обычно только в первом фрагменте. Частично собранный JSON бесполезен,
/// поэтому наружу вызовы отдаются лишь после закрытия потока.
/// </summary>
public sealed class ToolCallAssembler
{
    private readonly SortedDictionary<int, Entry> _entries = new();

    public void Accept(JsonElement toolCallsDelta)
    {
        foreach (var call in toolCallsDelta.EnumerateArray())
        {
            var index = call.TryGetProperty("index", out var indexElement) && indexElement.TryGetInt32(out var parsed)
                ? parsed
                : 0;

            if (!_entries.TryGetValue(index, out var entry))
            {
                entry = new Entry();
                _entries[index] = entry;
            }

            if (call.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
                entry.Id ??= id.GetString();

            if (!call.TryGetProperty("function", out var function))
                continue;

            if (function.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String)
                entry.Name ??= name.GetString();

            if (function.TryGetProperty("arguments", out var arguments) &&
                arguments.ValueKind == JsonValueKind.String)
            {
                entry.Arguments.Append(arguments.GetString());
            }
        }
    }

    /// <summary>Собранные вызовы в порядке index. Без имени вызов бессмыслен и отбрасывается.</summary>
    public IReadOnlyList<ToolCallEvent> Build() => _entries.Values
        .Where(entry => !string.IsNullOrEmpty(entry.Name))
        .Select(entry => new ToolCallEvent(
            entry.Id ?? Guid.NewGuid().ToString("n"),
            entry.Name!,
            entry.Arguments.Length == 0 ? "{}" : entry.Arguments.ToString()))
        .ToList();

    private sealed class Entry
    {
        public string? Id { get; set; }

        public string? Name { get; set; }

        public StringBuilder Arguments { get; } = new();
    }
}
