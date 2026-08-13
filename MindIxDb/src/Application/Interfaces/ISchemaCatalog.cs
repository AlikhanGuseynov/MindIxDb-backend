namespace MindIxDb.Application.Interfaces;

/// <summary>Строка каталога: таблица без колонок. То, что уходит в системный префикс.</summary>
public sealed record TableCatalogEntry(string Name, string? DisplayName, string? Description);

/// <summary>Найденная колонка с указанием таблицы.</summary>
public sealed record ColumnMatch(
    string Table,
    string Column,
    string Type,
    string? DisplayName,
    string? Description);

/// <summary>
/// Доступ к схеме для агента, разделённый на два уровня.
///
/// Уровень 1 — <see cref="GetCatalogAsync"/>: имена таблиц с описаниями, без колонок.
/// Дёшево, попадает в неизменный системный префикс и потому кэшируется провайдером.
///
/// Уровень 2 — <see cref="DescribeTablesAsync"/> и <see cref="SearchColumnsAsync"/>:
/// детали по колонкам, которые модель добирает тулами только для нужных таблиц.
/// Колонки составляют основной объём схемы, поэтому грузятся лениво.
///
/// Отдельный интерфейс, а не метод на ISchemaRevisionService: так его тривиально
/// подменить в evals, где схема берётся из сценария, а не из БД.
/// </summary>
public interface ISchemaCatalog
{
    Task<IReadOnlyList<TableCatalogEntry>> GetCatalogAsync(
        long projectId,
        long databaseId,
        Guid userId,
        CancellationToken ct = default);

    Task<IReadOnlyList<TableSchemaForPromptDto>> DescribeTablesAsync(
        long projectId,
        long databaseId,
        Guid userId,
        IReadOnlyList<string> names,
        CancellationToken ct = default);

    Task<IReadOnlyList<ColumnMatch>> SearchColumnsAsync(
        long projectId,
        long databaseId,
        Guid userId,
        string term,
        CancellationToken ct = default);
}
