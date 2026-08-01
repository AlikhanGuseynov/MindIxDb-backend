using MindIxDb.Application.Agent.Protocol;

namespace MindIxDb.Evals.Core.Harness;

/// <summary>
/// Приёмник событий, который ничего не делает.
///
/// В прогонах нет ни SignalR-клиента, ни строк Message/MessageStep в базе, поэтому
/// боевой SignalRAgentEventSink здесь не применим. Всё, что нужно для разбора,
/// остаётся в истории — её и возвращает харнесс.
/// </summary>
public sealed class NullAgentEventSink : IAgentEventSink
{
    public Task EmitAsync(AgentEvent agentEvent, CancellationToken ct = default) => Task.CompletedTask;
}
