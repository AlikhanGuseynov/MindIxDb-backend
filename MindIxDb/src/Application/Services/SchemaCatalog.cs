using Microsoft.Extensions.Caching.Memory;
using MindIxDb.Application.Interfaces;

namespace MindIxDb.Application.Services;

/// <summary>
/// Реализация <see cref="ISchemaCatalog"/> поверх SchemaRevisionService.
///
/// Кэш здесь обязателен, а не желателен: GetSchemaForPromptAsync делает проверку
/// доступа, полный Include(Tables).ThenInclude(Columns) и проигрывание fork-изменений
/// пользователя. Без кэша это выполнялось бы на каждый ход агента, а в старом движке —
/// вообще по пять раз на один вопрос.
/// </summary>
public sealed class SchemaCatalog : ISchemaCatalog
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);
    private const int MaxColumnMatches = 50;

    private readonly ISchemaRevisionService _schemaRevisionService;
    private readonly IMemoryCache _cache;

    public SchemaCatalog(ISchemaRevisionService schemaRevisionService, IMemoryCache cache)
    {
        _schemaRevisionService = schemaRevisionService;
        _cache = cache;
    }

    public async Task<IReadOnlyList<TableCatalogEntry>> GetCatalogAsync(
        long projectId,
        long databaseId,
        Guid userId,
        CancellationToken ct = default)
    {
        var schema = await GetSchemaAsync(projectId, databaseId, userId);

        return schema
            .Select(table => new TableCatalogEntry(table.Name, table.DisplayName, table.Description))
            .ToList();
    }

    public async Task<IReadOnlyList<TableSchemaForPromptDto>> DescribeTablesAsync(
        long projectId,
        long databaseId,
        Guid userId,
        IReadOnlyList<string> names,
        CancellationToken ct = default)
    {
        var schema = await GetSchemaAsync(projectId, databaseId, userId);

        if (names.Count == 0)
            return Array.Empty<TableSchemaForPromptDto>();

        var wanted = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);

        // Модель может назвать таблицу как отображаемым именем, так и техническим.
        return schema
            .Where(table => wanted.Contains(table.Name) ||
                            (table.DisplayName is not null && wanted.Contains(table.DisplayName)))
            .ToList();
    }

    public async Task<IReadOnlyList<ColumnMatch>> SearchColumnsAsync(
        long projectId,
        long databaseId,
        Guid userId,
        string term,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(term))
            return Array.Empty<ColumnMatch>();

        var schema = await GetSchemaAsync(projectId, databaseId, userId);
        var needle = term.Trim();

        return schema
            .SelectMany(table => table.Columns.Select(column => (table, column)))
            .Where(pair => Matches(pair.column, pair.table, needle))
            .Take(MaxColumnMatches)
            .Select(pair => new ColumnMatch(
                pair.table.Name,
                pair.column.Name,
                pair.column.Type,
                pair.column.DisplayName,
                pair.column.Description))
            .ToList();
    }

    private static bool Matches(ColumnSchemaForPromptDto column, TableSchemaForPromptDto table, string needle) =>
        Contains(column.Name, needle) ||
        Contains(column.DisplayName, needle) ||
        Contains(column.Description, needle) ||
        Contains(table.Name, needle);

    private static bool Contains(string? value, string needle) =>
        value is not null && value.Contains(needle, StringComparison.OrdinalIgnoreCase);

    private Task<List<TableSchemaForPromptDto>> GetSchemaAsync(long projectId, long databaseId, Guid userId)
    {
        // Ключ включает userId: fork-изменения схемы приватны для пользователя.
        var key = $"schema-catalog:{projectId}:{databaseId}:{userId}";

        return _cache.GetOrCreateAsync(key, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheTtl;
            return _schemaRevisionService.GetSchemaForPromptAsync(projectId, databaseId, userId);
        })!;
    }
}
