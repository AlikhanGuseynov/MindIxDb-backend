public interface IChatSummaryService
{
    Task<string> GetSummaryAsync(long chatId, CancellationToken ct);
    Task<string> EnsureUpToDateAsync(long chatId, int recentWindow, CancellationToken ct);

    /// <summary>
    /// Структурный контекст сессии из прошлых ходов чата (установленная метрика, бизнес-вопрос, цель).
    /// Берётся из персистнутого плана последнего ответа (Message.AiAnswer). null — если нечего переносить.
    /// </summary>
    Task<string?> GetStructuredSessionContextAsync(long chatId, CancellationToken ct);
}
