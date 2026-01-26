public interface IChatSummaryService
{
    Task<string> GetSummaryAsync(long chatId, CancellationToken ct);
    Task<string> EnsureUpToDateAsync(long chatId, int recentWindow, CancellationToken ct);
}
