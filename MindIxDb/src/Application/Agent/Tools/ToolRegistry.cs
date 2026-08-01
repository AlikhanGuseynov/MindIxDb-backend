namespace MindIxDb.Application.Agent.Tools;

/// <summary>
/// Реестр тулов. Аналог ToolRouter в Codex: собирает спеки для промпта
/// и диспетчеризует вызовы по имени.
///
/// Неизвестное имя тула — не исключение, а обычный неуспешный результат:
/// модель ошиблась, ей надо об этом сказать и дать исправиться, а не ронять ход.
/// </summary>
public sealed class ToolRegistry
{
    private readonly Dictionary<string, IAgentTool> _tools;

    public ToolRegistry(IEnumerable<IAgentTool> tools)
    {
        _tools = tools.ToDictionary(tool => tool.Spec.Name, StringComparer.OrdinalIgnoreCase);
        Specs = _tools.Values.Select(tool => tool.Spec).ToList();
    }

    /// <summary>Спеки в том виде, в котором они уходят в запрос к модели.</summary>
    public IReadOnlyList<ToolSpec> Specs { get; }

    public async Task<ToolOutcome> InvokeAsync(
        string toolName,
        ToolInvocation invocation,
        CancellationToken ct = default)
    {
        if (!_tools.TryGetValue(toolName, out var tool))
        {
            var available = string.Join(", ", _tools.Keys);
            return ToolOutcome.Fail($"неизвестный инструмент '{toolName}'. Доступны: {available}");
        }

        try
        {
            return await tool.InvokeAsync(invocation, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Падение тула — штатная ситуация для агента: модель увидит текст ошибки
            // и решит, чинить запрос или идти другим путём.
            return ToolOutcome.Fail(ex.Message);
        }
    }
}
