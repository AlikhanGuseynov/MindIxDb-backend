using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using mindixdb.Infrastructure.DbContexts;
using Microsoft.EntityFrameworkCore;

public class SubscriptionRunner : ISubscriptionRunner
{
    private const int DefaultLimit = 200;
    private const int MaxTextRows = 10;
    private const int HashRows = 20;
    private static readonly TimeSpan ExecutionTimeout = TimeSpan.FromSeconds(20);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly AppDbContext _db;
    private readonly ISubscriptionQueryExecutor _executor;
    private readonly ITelegramSender _telegramSender;
    private readonly CsvExporter _csvExporter;

    public SubscriptionRunner(
        AppDbContext db,
        ISubscriptionQueryExecutor executor,
        ITelegramSender telegramSender,
        CsvExporter csvExporter)
    {
        _db = db;
        _executor = executor;
        _telegramSender = telegramSender;
        _csvExporter = csvExporter;
    }

    public async Task<SubscriptionRun> RunAsync(Subscription subscription, bool isTest, CancellationToken cancellationToken)
    {
        var startedAt = DateTime.UtcNow;
        var run = new SubscriptionRun
        {
            SubscriptionId = subscription.Id,
            StartedAtUtc = startedAt,
            Status = SubscriptionRunStatus.Failed,
            CreatedAtUtc = startedAt
        };

        try
        {
            var database = subscription.Database ?? await _db.Databases.AsNoTracking()
                .FirstOrDefaultAsync(d => d.Id == subscription.DatabaseId, cancellationToken)
                ?? throw new CustomException(ErrorCode.DatabaseNotFound);

            var sql = EnsureSelectWithLimit(subscription.SqlText);
            var json = await ExecuteWithTimeoutAsync(database, sql, cancellationToken);
            var result = ParseResult(json);

            var hash = ComputeHash(result.Columns, result.Rows, HashRows);
            run.ResultHash = hash;
            run.Rows = result.RowCount;

            if (subscription.DedupEnabled && !isTest && string.Equals(subscription.LastResultHash, hash, StringComparison.Ordinal))
            {
                run.Status = SubscriptionRunStatus.DedupSkipped;
                run.FinishedAtUtc = DateTime.UtcNow;
                subscription.LastRunAtUtc = run.FinishedAtUtc;
                subscription.UpdatedAtUtc = run.FinishedAtUtc ?? startedAt;

                _db.SubscriptionRuns.Add(run);
                await _db.SaveChangesAsync(cancellationToken);
                return run;
            }

            var message = BuildMessage(subscription, result, isTest);
            if (result.Rows.Count > MaxTextRows)
            {
                var csvRows = result.Rows;
                var fileName = BuildFileName(subscription.Name, startedAt);
                var bytes = _csvExporter.Export(result.Columns, csvRows);
                await _telegramSender.SendFileAsync(subscription.TelegramConnectionId, fileName, bytes, message, cancellationToken);
                run.SentAs = SubscriptionRunSentAs.Csv;
            }
            else
            {
                await _telegramSender.SendMessageAsync(subscription.TelegramConnectionId, message, cancellationToken);
                run.SentAs = SubscriptionRunSentAs.Text;
            }

            run.Status = SubscriptionRunStatus.Success;
            run.FinishedAtUtc = DateTime.UtcNow;
            subscription.LastRunAtUtc = run.FinishedAtUtc;
            subscription.LastResultHash = hash;
            subscription.UpdatedAtUtc = run.FinishedAtUtc ?? startedAt;
        }
        catch (Exception ex)
        {
            run.Status = SubscriptionRunStatus.Failed;
            run.FinishedAtUtc = DateTime.UtcNow;
            var errorMessage = ex is CustomException custom
                ? BuildCustomErrorMessage(custom)
                : ex.Message;
            run.Error = errorMessage.Length > 2000 ? errorMessage[..2000] : errorMessage;
            subscription.LastRunAtUtc = run.FinishedAtUtc;
            subscription.UpdatedAtUtc = run.FinishedAtUtc ?? startedAt;
        }

        _db.SubscriptionRuns.Add(run);
        await _db.SaveChangesAsync(cancellationToken);
        return run;
    }

    private async Task<string> ExecuteWithTimeoutAsync(Database database, string sql, CancellationToken cancellationToken)
    {
        using var timeoutCts = new CancellationTokenSource(ExecutionTimeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        var task = _executor.ExecuteAsync(database, sql, linked.Token);
        var completed = await Task.WhenAny(task, Task.Delay(ExecutionTimeout, linked.Token));
        if (completed != task)
            throw new TimeoutException("Превышено время выполнения запроса");

        return await task;
    }

    private static SubscriptionQueryResult ParseResult(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        if (root.TryGetProperty("error", out var error))
        {
            var detail = root.TryGetProperty("detail", out var detailElement)
                ? detailElement.GetString()
                : null;
            throw new InvalidOperationException(detail ?? error.GetString() ?? "Ошибка выполнения запроса");
        }

        var columns = root.GetProperty("columns")
            .EnumerateArray()
            .Select(c => c.GetProperty("name").GetString() ?? string.Empty)
            .ToList();

        var rows = new List<IReadOnlyList<string?>>();
        foreach (var row in root.GetProperty("rows").EnumerateArray())
        {
            var values = row.EnumerateArray().Select(ToCellString).ToList();
            rows.Add(values);
        }

        return new SubscriptionQueryResult
        {
            Columns = columns,
            Rows = rows,
            RowCount = root.TryGetProperty("rowCount", out var count) ? count.GetInt32() : rows.Count,
            Truncated = root.TryGetProperty("truncated", out var truncated) && truncated.GetBoolean()
        };
    }

    private static string? ToCellString(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.Null => null,
            JsonValueKind.String => element.GetString(),
            _ => element.ToString()
        };
    }

    private static string ComputeHash(IReadOnlyList<string> columns, IReadOnlyList<IReadOnlyList<string?>> rows, int maxRows)
    {
        var payload = JsonSerializer.Serialize(new
        {
            columns,
            rows = rows.Take(maxRows).ToList()
        }, JsonOptions);

        using var sha = SHA256.Create();
        var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(bytes);
    }

    private static string BuildMessage(Subscription subscription, SubscriptionQueryResult result, bool isTest)
    {
        var builder = new StringBuilder();
        var prefix = isTest ? "[TEST] " : string.Empty;
        builder.AppendLine($"{prefix}{subscription.Name}");
        builder.AppendLine($"{DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC");
        builder.AppendLine($"Rows: {result.RowCount}");

        if (result.Rows.Count == 0)
            return builder.ToString().TrimEnd();

        builder.AppendLine(string.Join(" | ", result.Columns));
        foreach (var row in result.Rows.Take(MaxTextRows))
        {
            builder.AppendLine(string.Join(" | ", row.Select(v => v ?? string.Empty)));
        }

        return builder.ToString().TrimEnd();
    }

    private static string EnsureSelectWithLimit(string sql)
    {
        var trimmed = sql.Trim();
        if (!Regexes.SelectOnly.IsMatch(trimmed))
            throw new InvalidOperationException("Только SELECT разрешён");
        if (Regexes.Forbidden.IsMatch(trimmed))
            throw new InvalidOperationException("Запрещённый оператор в SQL");
        if (trimmed.Contains(';'))
            throw new InvalidOperationException("Несколько выражений запрещено");
        if (!Regexes.LimitRegex.IsMatch(trimmed))
            trimmed = $"{trimmed}\nLIMIT {DefaultLimit}";

        return trimmed;
    }

    private static string BuildFileName(string name, DateTime utcNow)
    {
        var safe = new string(name.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
        return $"{safe}_{utcNow:yyyyMMdd_HHmmss}.csv";
    }

    private static string BuildCustomErrorMessage(CustomException exception)
    {
        if (exception.Errors.Count == 0)
            return exception.Message;

        var parts = exception.Errors
            .Take(3)
            .Select(error => $"{error.ErrorCode}:{error.Error} - {error.Message}");

        return string.Join("; ", parts);
    }

    private class SubscriptionQueryResult
    {
        public List<string> Columns { get; init; } = new();
        public List<IReadOnlyList<string?>> Rows { get; init; } = new();
        public int RowCount { get; init; }
        public bool Truncated { get; init; }
    }

    private static class Regexes
    {
        public static readonly System.Text.RegularExpressions.Regex SelectOnly =
            new(@"^\s*(SELECT|WITH)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);

        public static readonly System.Text.RegularExpressions.Regex Forbidden =
            new(@"\b(INSERT|UPDATE|DELETE|DROP|ALTER|TRUNCATE|CREATE)\b",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);

        public static readonly System.Text.RegularExpressions.Regex LimitRegex =
            new(@"\bLIMIT\s+\d+\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);
    }
}
