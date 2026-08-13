using System.Text.RegularExpressions;

namespace MindIxDb.Infrastructure.Observability;

/// <summary>
/// Точечно вырезает секреты из текста перед отправкой в Langfuse: пароли,
/// значения connection string, API-ключи, Bearer-токены, ключи OpenAI.
///
/// Раньше здесь были ещё два широких правила — «любая строка в кавычках длиннее
/// 32 символов». Они были рассчитаны на старых провайдеров, где в Langfuse уходил
/// один плоский текстовый промпт, и там ловили «на всякий случай» непонятные
/// длинные литералы. Для JSON-полезной нагрузки нового клиента моделей (messages,
/// tool_calls) это правило вырезало ЛЮБОЕ содержательное поле — системный промпт,
/// сообщения пользователя, аргументы тулов, — оставляя в трейсе только структуру
/// и превращая LogPayloads=true в бесполезную настройку. Убраны намеренно:
/// они не были специфичны к секретам, только к длине.
/// </summary>
public static class LangfusePayloadRedactor
{
    private static readonly Regex PasswordRegex =
        new(@"(?i)\b(password|pwd)\s*=\s*[^;\s]+", RegexOptions.Compiled);

    private static readonly Regex ConnectionStringValueRegex =
        new(@"(?i)\b(host|server|data source|username|user id|userid|uid|database)\s*=\s*[^;\s]+",
            RegexOptions.Compiled);

    private static readonly Regex ApiKeyRegex =
        new(@"(?i)\b(api[_-]?key)\s*[:=]\s*[^,\s""']+", RegexOptions.Compiled);

    private static readonly Regex BearerRegex =
        new(@"(?i)\bbearer\s+[a-z0-9\-._~+/]+=*", RegexOptions.Compiled);

    private static readonly Regex OpenAiKeyRegex =
        new(@"(?i)\bsk-[a-z0-9]{16,}\b", RegexOptions.Compiled);

    public static string Redact(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return input;
        }

        var sanitized = PasswordRegex.Replace(input, "$1=[REDACTED]");
        sanitized = ConnectionStringValueRegex.Replace(sanitized, "$1=[REDACTED]");
        sanitized = ApiKeyRegex.Replace(sanitized, "$1=[REDACTED]");
        sanitized = BearerRegex.Replace(sanitized, "Bearer [REDACTED]");
        sanitized = OpenAiKeyRegex.Replace(sanitized, "sk-[REDACTED]");

        return sanitized;
    }
}
