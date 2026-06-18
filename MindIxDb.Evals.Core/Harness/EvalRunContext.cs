using Microsoft.Data.Sqlite;
using MindIxDb.Evals.Core.Model;

namespace MindIxDb.Evals.Core.Harness;

/// <summary>
/// Scoped-холдер состояния одного прогона. Заполняется харнессом перед запуском
/// и читается подменёнными сервисами (EvalPromptBuilder, EvalSqlExecutor) внутри того же scope.
/// </summary>
public sealed class EvalRunContext
{
    public GoldenScenario Scenario { get; set; } = null!;
    public PromptVariant Variant { get; set; } = PromptVariant.Baseline;

    /// <summary>Открытое соединение к in-memory SQLite с засеянными данными сценария.</summary>
    public SqliteConnection Connection { get; set; } = null!;
}
