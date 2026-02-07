using MindIxDb.Application.Orchestration;

public interface IIntentAnalyzer
{
    Task<StructuredIntent> AnalyzeAsync(
        string userQuestion,
        string? chatContext,
        string schemaDescription,
        CancellationToken ct);
}
