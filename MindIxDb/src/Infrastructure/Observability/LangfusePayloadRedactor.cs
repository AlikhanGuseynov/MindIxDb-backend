using System.Text.RegularExpressions;

namespace MindIxDb.Infrastructure.Observability;

public static class LangfusePayloadRedactor
{
    private const int LongLiteralThreshold = 32;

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

    private static readonly Regex LongSingleQuotedRegex =
        new($@"'[^'\r\n]{{{LongLiteralThreshold},}}'", RegexOptions.Compiled);

    private static readonly Regex LongDoubleQuotedRegex =
        new($@"""[^""\r\n]{{{LongLiteralThreshold},}}""", RegexOptions.Compiled);

    public static string Redact(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return input;
        }

        var sanitized = PasswordRegex.Replace(input, "$1=[REDACTED]");
        // sanitized = ConnectionStringValueRegex.Replace(sanitized, "$1=[REDACTED]");
        // sanitized = ApiKeyRegex.Replace(sanitized, "$1=[REDACTED]");
        // sanitized = BearerRegex.Replace(sanitized, "Bearer [REDACTED]");
        // sanitized = OpenAiKeyRegex.Replace(sanitized, "sk-[REDACTED]");
        // sanitized = LongSingleQuotedRegex.Replace(sanitized, "'[REDACTED]'");
        // sanitized = LongDoubleQuotedRegex.Replace(sanitized, "\"[REDACTED]\"");

        return input;
    }
}
