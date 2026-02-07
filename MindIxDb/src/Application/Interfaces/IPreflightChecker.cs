using MindIxDb.Application.Orchestration;

public interface IPreflightChecker
{
    Task<PreflightReport> CheckAsync(
        StructuredIntent intent,
        long databaseId,
        string schemaDescription,
        CancellationToken ct);
}
