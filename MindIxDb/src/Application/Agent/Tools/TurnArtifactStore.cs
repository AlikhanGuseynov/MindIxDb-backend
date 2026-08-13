using System.Collections.Concurrent;

namespace MindIxDb.Application.Agent.Tools;

/// <summary>
/// Результаты запросов текущего хода, доступные по CallId.
///
/// Нужен, потому что в history-driven модели нет общего ctx.Results: тулы не видят
/// друг друга. Но build_chart обязан получить строки, которые вернул конкретный
/// execute_sql — модель ссылается на него через sourceCallId.
///
/// Хранится только то, что модель видеть не должна (полные строки); в истории
/// остаётся лишь превью.
/// </summary>
public sealed class TurnArtifactStore
{
    private readonly ConcurrentDictionary<string, string> _tableJsonByCallId = new();

    public void StoreTable(string callId, string tableJson) => _tableJsonByCallId[callId] = tableJson;

    public bool TryGetTable(string callId, out string tableJson) =>
        _tableJsonByCallId.TryGetValue(callId, out tableJson!);

    public IReadOnlyCollection<string> KnownCallIds => _tableJsonByCallId.Keys.ToList();
}
