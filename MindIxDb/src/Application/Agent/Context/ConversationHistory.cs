using MindIxDb.Application.Agent.Protocol;

namespace MindIxDb.Application.Agent.Context;

/// <summary>
/// Линейная история треда — единственный источник состояния агента.
///
/// Главный инвариант: пара ToolCall / ToolResult с одним CallId никогда не
/// разрывается. Именно нарушение этого инварианта — типовая причина того, что
/// агент «забывает» и перевызывает уже сделанное: модель видит вызов без
/// результата (или наоборот) и достраивает недостающее выдумкой.
/// Поэтому компакция режет историю только по границам ходов пользователя.
/// </summary>
public sealed class ConversationHistory
{
    private readonly List<ThreadItem> _items = new();

    public ConversationHistory()
    {
    }

    public ConversationHistory(IEnumerable<ThreadItem> items) => _items.AddRange(items);

    public IReadOnlyList<ThreadItem> Items => _items;

    public int Count => _items.Count;

    public void Append(ThreadItem item) => _items.Add(item);

    public void AppendRange(IEnumerable<ThreadItem> items) => _items.AddRange(items);

    public int EstimateTokens() => TokenEstimator.Estimate(_items);

    /// <summary>Снимок для отправки в модель. Копия — чтобы поток не видел дозаписей.</summary>
    public IReadOnlyList<ThreadItem> Snapshot() => _items.ToList();

    public bool NeedsCompaction(int tokenLimit) => EstimateTokens() > tokenLimit;

    /// <summary>
    /// Граница хода — сообщение пользователя. Только в такой точке история
    /// заведомо не разрывает пару вызов/результат: любой ToolCall и его
    /// ToolResult всегда лежат между двумя пользовательскими сообщениями.
    /// </summary>
    public static bool IsTurnBoundary(ThreadItem item) => item is UserMessageItem;

    /// <summary>
    /// Ищет индекс, до которого историю можно свернуть, оставив в хвосте
    /// примерно <paramref name="keepRecentTokens"/> токенов.
    ///
    /// Возвращает 0, если подходящей границы нет — тогда компактить нечего
    /// и надо разбираться с размером отдельных элементов, а не резать историю.
    /// </summary>
    public int FindCompactionCut(int keepRecentTokens)
    {
        var accumulated = 0;

        // Идём с конца: копим хвост, который хотим сохранить дословно,
        // и останавливаемся на первой границе хода за его пределами.
        for (var index = _items.Count - 1; index > 0; index--)
        {
            accumulated += TokenEstimator.Estimate(_items[index]);

            if (accumulated >= keepRecentTokens && IsTurnBoundary(_items[index]))
                return index;
        }

        return 0;
    }

    /// <summary>
    /// Заменяет начало истории на сводку. Возвращает число свёрнутых элементов.
    /// </summary>
    public int ApplyCompaction(int cutIndex, string summary)
    {
        if (cutIndex <= 0 || cutIndex >= _items.Count)
            return 0;

        var compacted = _items.Take(cutIndex).ToList();
        _items.RemoveRange(0, cutIndex);
        _items.Insert(0, new CompactionItem(summary));

        return compacted.Count;
    }

    /// <summary>
    /// Проверка инварианта. Вызывается в тестах и в Debug после компакции:
    /// дешевле поймать разрыв пары здесь, чем ловить «агент забыл» в проде.
    /// </summary>
    public bool ArePairsIntact()
    {
        var calls = _items.OfType<ToolCallItem>().Select(item => item.CallId).ToHashSet();
        var results = _items.OfType<ToolResultItem>().Select(item => item.CallId).ToHashSet();

        return calls.SetEquals(results);
    }
}
