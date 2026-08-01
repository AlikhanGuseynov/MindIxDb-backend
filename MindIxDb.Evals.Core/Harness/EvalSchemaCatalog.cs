using MindIxDb.Application.Interfaces;
using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Evals.Core.Harness;

/// <summary>
/// Схема из сценария вместо схемы из БД.
///
/// Единственная подмена, которая нужна новому движку помимо ISqlExecutor: агент
/// узнаёт о структуре базы только через ISchemaCatalog. Прежде на этом месте был
/// декоратор EvalPromptBuilder, вынужденный реализовывать все восемь методов
/// IPromptBuilder ради подмены одного.
/// </summary>
public sealed class EvalSchemaCatalog : ISchemaCatalog
{
    private const int MaxColumnMatches = 50;

    private readonly EvalRunContext _run;

    public EvalSchemaCatalog(EvalRunContext run) => _run = run;

    public Task<IReadOnlyList<TableCatalogEntry>> GetCatalogAsync(
        long projectId,
        long databaseId,
        Guid userId,
        CancellationToken ct = default)
    {
        IReadOnlyList<TableCatalogEntry> catalog = _run.Scenario.Schema
            .Select(table => new TableCatalogEntry(table.Name, null, table.Description))
            .ToList();

        return Task.FromResult(catalog);
    }

    public Task<IReadOnlyList<TableSchemaForPromptDto>> DescribeTablesAsync(
        long projectId,
        long databaseId,
        Guid userId,
        IReadOnlyList<string> names,
        CancellationToken ct = default)
    {
        var wanted = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);

        IReadOnlyList<TableSchemaForPromptDto> tables = ToPromptSchema(_run.Scenario.Schema)
            .Where(table => wanted.Contains(table.Name))
            .ToList();

        return Task.FromResult(tables);
    }

    public Task<IReadOnlyList<ColumnMatch>> SearchColumnsAsync(
        long projectId,
        long databaseId,
        Guid userId,
        string term,
        CancellationToken ct = default)
    {
        IReadOnlyList<ColumnMatch> matches = ToPromptSchema(_run.Scenario.Schema)
            .SelectMany(table => table.Columns.Select(column => (table, column)))
            .Where(pair =>
                Contains(pair.column.Name, term) ||
                Contains(pair.column.Description, term) ||
                Contains(pair.table.Name, term))
            .Take(MaxColumnMatches)
            .Select(pair => new ColumnMatch(
                pair.table.Name,
                pair.column.Name,
                pair.column.Type,
                pair.column.DisplayName,
                pair.column.Description))
            .ToList();

        return Task.FromResult(matches);
    }

    private static bool Contains(string? value, string needle) =>
        value is not null && value.Contains(needle, StringComparison.OrdinalIgnoreCase);

    internal static List<TableSchemaForPromptDto> ToPromptSchema(IEnumerable<TableSpec> tables)
    {
        var result = new List<TableSchemaForPromptDto>();
        long tableId = 1;
        long columnId = 1;

        foreach (var table in tables)
        {
            result.Add(new TableSchemaForPromptDto
            {
                Id = tableId++,
                Name = table.Name,
                Description = table.Description,
                Columns = table.Columns.Select(column => new ColumnSchemaForPromptDto
                {
                    Id = columnId++,
                    Name = column.Name,
                    Type = column.Type,
                    Description = column.Description,
                    IsPrimaryKey = column.PrimaryKey,
                    IsForeignKey = column.ForeignKey,
                    ReferenceTableName = column.ReferenceTableName,
                    ReferenceColumnName = column.ReferenceColumnName
                }).ToList()
            });
        }

        return result;
    }
}
