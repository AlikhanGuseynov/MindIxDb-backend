public interface ITelegramConnectionBridge
{
    Task SyncFromIntegrationAsync(long projectId, long integrationConnectionId, CancellationToken ct = default);
}
