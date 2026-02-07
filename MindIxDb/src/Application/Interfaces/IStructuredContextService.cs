using MindIxDb.Application.Orchestration;
using MindIxDb.Domain.Entities;

public interface IStructuredContextService
{
    Task<StructuredChatContext> GetOrCreateAsync(long chatId, CancellationToken ct);

    Task UpdateAfterExecutionAsync(
        long chatId,
        StructuredIntent intent,
        OrchestrationContext orchestrationCtx,
        string? lastSql,
        CancellationToken ct);
}
