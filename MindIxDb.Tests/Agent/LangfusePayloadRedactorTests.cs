using MindIxDb.Infrastructure.Observability;

namespace MindIxDb.Tests.Agent;

/// <summary>
/// Регрессия на баг из прода: длинное поле "content" в JSON-запросе к модели
/// целиком вырезалось как "подозрительно длинный литерал в кавычках", хотя
/// в нём не было ничего секретного — просто системный промпт или сообщение
/// пользователя. Trace в Langfuse превращался в нечитаемый набор "[REDACTED]".
/// </summary>
public class LangfusePayloadRedactorTests
{
    [Fact]
    public void Long_json_content_field_is_not_touched()
    {
        var payload = """{"model":"gpt-5","messages":[{"role":"system","content":"Ты — аналитик данных. Твоя задача — провести полноценное аналитическое исследование и дать структурированный ответ."}]}""";

        var result = LangfusePayloadRedactor.Redact(payload);

        Assert.Equal(payload, result);
    }

    [Fact]
    public void Long_tool_call_arguments_are_not_touched()
    {
        var payload = """{"tool_calls":[{"function":{"name":"execute_sql","arguments":"{\"sql\":\"SELECT customer_id, sum(amount) FROM orders GROUP BY customer_id\"}"}}]}""";

        var result = LangfusePayloadRedactor.Redact(payload);

        Assert.Equal(payload, result);
    }

    [Fact]
    public void Password_in_connection_string_is_redacted()
    {
        var result = LangfusePayloadRedactor.Redact("Host=localhost;Password=s3cr3t;Database=mindixdb");

        Assert.DoesNotContain("s3cr3t", result);
        Assert.Contains("Password=[REDACTED]", result);
    }

    [Fact]
    public void Bearer_token_is_redacted()
    {
        var result = LangfusePayloadRedactor.Redact("Authorization: Bearer abcDEF123.xyz789");

        Assert.DoesNotContain("abcDEF123", result);
        Assert.Contains("Bearer [REDACTED]", result);
    }

    [Fact]
    public void OpenAi_key_is_redacted_even_inside_long_json()
    {
        var payload = """{"note":"случайно вставленный ключ sk-abcdefghijklmnopqrstuvwxyz1234567890 в тексте сообщения"}""";

        var result = LangfusePayloadRedactor.Redact(payload);

        Assert.DoesNotContain("abcdefghijklmnopqrstuvwxyz", result);
        Assert.Contains("sk-[REDACTED]", result);
    }

    [Fact]
    public void Empty_input_passes_through()
    {
        Assert.Equal("", LangfusePayloadRedactor.Redact(""));
    }
}
