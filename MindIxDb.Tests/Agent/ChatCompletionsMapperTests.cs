using System.Text.Json;
using MindIxDb.Application.Agent.Model;
using MindIxDb.Application.Agent.Protocol;
using MindIxDb.Application.Agent.Tools;

namespace MindIxDb.Tests.Agent;

public class ChatCompletionsMapperTests
{
    /// <summary>
    /// Главное правило протокола: подряд идущие вызовы тулов — одно assistant-сообщение.
    /// Отданные по отдельности, они приводят к отказу провайдера, а не к понятной ошибке.
    /// </summary>
    [Fact]
    public void Consecutive_tool_calls_collapse_into_single_assistant_message()
    {
        var history = new List<ThreadItem>
        {
            new UserMessageItem("покажи выручку"),
            new ToolCallItem("call-1", "describe_tables", "{\"names\":[\"orders\"]}"),
            new ToolCallItem("call-2", "search_columns", "{\"term\":\"сумма\"}"),
            new ToolResultItem("call-1", "describe_tables", "orders: ...", true),
            new ToolResultItem("call-2", "search_columns", "orders.amount", true)
        };

        var messages = ChatCompletionsMapper.BuildMessages("системный промпт", history);
        var json = JsonSerializer.SerializeToElement(messages);

        var roles = json.EnumerateArray()
            .Select(message => message.GetProperty("role").GetString())
            .ToList();

        Assert.Equal(new[] { "system", "user", "assistant", "tool", "tool" }, roles);

        var assistant = json[2];
        Assert.Equal(2, assistant.GetProperty("tool_calls").GetArrayLength());
        Assert.Equal("call-1", assistant.GetProperty("tool_calls")[0].GetProperty("id").GetString());
        Assert.Equal("call-2", assistant.GetProperty("tool_calls")[1].GetProperty("id").GetString());
    }

    [Fact]
    public void Tool_result_carries_tool_call_id()
    {
        var history = new List<ThreadItem>
        {
            new ToolCallItem("call-7", "execute_sql", "{}"),
            new ToolResultItem("call-7", "execute_sql", "{\"rowCount\":3}", true)
        };

        var json = JsonSerializer.SerializeToElement(
            ChatCompletionsMapper.BuildMessages("prompt", history));

        var toolMessage = json[2];
        Assert.Equal("tool", toolMessage.GetProperty("role").GetString());
        Assert.Equal("call-7", toolMessage.GetProperty("tool_call_id").GetString());
    }

    [Fact]
    public void Compaction_becomes_system_message()
    {
        var history = new List<ThreadItem> { new CompactionItem("уже посчитана выручка за Q1") };

        var json = JsonSerializer.SerializeToElement(
            ChatCompletionsMapper.BuildMessages("prompt", history));

        Assert.Equal("system", json[1].GetProperty("role").GetString());
        Assert.Contains("выручка за Q1", json[1].GetProperty("content").GetString());
    }

    [Fact]
    public void Tool_schema_is_embedded_as_object_not_string()
    {
        var specs = new List<ToolSpec>
        {
            new("execute_sql", "выполняет SQL", """{"type":"object","properties":{"sql":{"type":"string"}}}""")
        };

        var json = JsonSerializer.SerializeToElement(ChatCompletionsMapper.BuildTools(specs));
        var parameters = json[0].GetProperty("function").GetProperty("parameters");

        Assert.Equal(JsonValueKind.Object, parameters.ValueKind);
        Assert.Equal("object", parameters.GetProperty("type").GetString());
    }

    /// <summary>Аргументы приезжают фрагментами — собранный JSON должен быть валиден.</summary>
    [Fact]
    public void Assembler_reassembles_fragmented_arguments()
    {
        var assembler = new ToolCallAssembler();

        assembler.Accept(Delta("""[{"index":0,"id":"call-1","function":{"name":"execute_sql","arguments":"{\"sql\":"}}]"""));
        assembler.Accept(Delta("""[{"index":0,"function":{"arguments":"\"select 1\""}}]"""));
        assembler.Accept(Delta("""[{"index":0,"function":{"arguments":"}"}}]"""));

        var call = Assert.Single(assembler.Build());

        Assert.Equal("call-1", call.CallId);
        Assert.Equal("execute_sql", call.Name);

        using var parsed = JsonDocument.Parse(call.ArgumentsJson);
        Assert.Equal("select 1", parsed.RootElement.GetProperty("sql").GetString());
    }

    [Fact]
    public void Assembler_keeps_parallel_calls_ordered_by_index()
    {
        var assembler = new ToolCallAssembler();

        // Провайдер может прислать второй вызов раньше первого.
        assembler.Accept(Delta("""[{"index":1,"id":"b","function":{"name":"second","arguments":"{}"}}]"""));
        assembler.Accept(Delta("""[{"index":0,"id":"a","function":{"name":"first","arguments":"{}"}}]"""));

        var calls = assembler.Build();

        Assert.Equal(new[] { "first", "second" }, calls.Select(call => call.Name));
    }

    [Fact]
    public void Assembler_defaults_missing_arguments_to_empty_object()
    {
        var assembler = new ToolCallAssembler();
        assembler.Accept(Delta("""[{"index":0,"id":"a","function":{"name":"recall"}}]"""));

        Assert.Equal("{}", Assert.Single(assembler.Build()).ArgumentsJson);
    }

    private static JsonElement Delta(string json) => JsonDocument.Parse(json).RootElement.Clone();
}
