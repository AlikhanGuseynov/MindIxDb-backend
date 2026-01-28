using MindIxDb.Infrastructure.Observability;
using Xunit;

public class LangfusePayloadRedactorTests
{
    [Fact]
    public void Redact_RedactsConnectionStringAndPassword()
    {
        var input = "Host=localhost;Port=5432;Database=mindixdb;Username=postgres;Password=secret;";

        var output = LangfusePayloadRedactor.Redact(input);

        Assert.DoesNotContain("secret", output, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Password=[REDACTED]", output, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Host=[REDACTED]", output, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Database=[REDACTED]", output, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Username=[REDACTED]", output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Redact_RedactsLongSqlLiterals()
    {
        var longLiteral = new string('a', 64);
        var input = $"SELECT * FROM logs WHERE note = '{longLiteral}'";

        var output = LangfusePayloadRedactor.Redact(input);

        Assert.DoesNotContain(longLiteral, output, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("'[REDACTED]'", output, StringComparison.OrdinalIgnoreCase);
    }
}
