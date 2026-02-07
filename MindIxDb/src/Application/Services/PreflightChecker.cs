using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using mindixdb.Infrastructure.DbContexts;
using MindIxDb.Application.Orchestration;

public class PreflightChecker : IPreflightChecker
{
    private readonly AppDbContext _db;
    private readonly ILogger<PreflightChecker> _logger;

    public PreflightChecker(AppDbContext db, ILogger<PreflightChecker> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<PreflightReport> CheckAsync(
        StructuredIntent intent,
        long databaseId,
        string schemaDescription,
        CancellationToken ct)
    {
        _logger.LogDebug("Running pre-flight checks for intent type={Type}", intent.Type);

        var blockers = new List<string>();
        var warnings = new List<string>();
        var suggestions = new List<string>();
        var edgeCases = new List<EdgeCase>();

        // 1. Check database exists and is accessible
        var database = await _db.Databases
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == databaseId, ct);

        if (database is null)
        {
            blockers.Add("База данных не найдена. Проверьте настройки чата.");
            return BuildReport(blockers, warnings, suggestions, edgeCases);
        }

        // 2. Check schema is not empty
        if (string.IsNullOrWhiteSpace(schemaDescription) || schemaDescription.Length < 20)
        {
            blockers.Add("Схема базы данных пуста. Необходимо сначала синхронизировать схему.");
            return BuildReport(blockers, warnings, suggestions, edgeCases);
        }

        // 3. Predict edge cases based on intent type
        PredictEdgeCases(intent, edgeCases, warnings, suggestions);

        // 4. Check for general_question type (no SQL needed)
        if (intent.Type == "general_question")
        {
            suggestions.Add("Этот вопрос не требует SQL-запроса. Будет дан текстовый ответ.");
        }

        var report = BuildReport(blockers, warnings, suggestions, edgeCases);

        _logger.LogInformation(
            "Pre-flight complete: canProceed={CanProceed}, blockers={Blockers}, warnings={Warnings}, edgeCases={EdgeCases}",
            report.CanProceed, report.Blockers.Count, report.Warnings.Count, report.PredictedEdgeCases.Count);

        return report;
    }

    private static void PredictEdgeCases(
        StructuredIntent intent,
        List<EdgeCase> edgeCases,
        List<string> warnings,
        List<string> suggestions)
    {
        switch (intent.Type)
        {
            case "comparison":
                edgeCases.Add(new EdgeCase
                {
                    Code = "EMPTY_GROUP",
                    Description = "Одна из групп сравнения может быть пустой",
                    Severity = EdgeCaseSeverity.Warning,
                    Mitigation = "Добавить проверку на пустые результаты в каждой группе"
                });
                edgeCases.Add(new EdgeCase
                {
                    Code = "UNEQUAL_PERIODS",
                    Description = "Периоды сравнения могут иметь разное количество данных",
                    Severity = EdgeCaseSeverity.Info,
                    Mitigation = "Уведомить пользователя о разнице в объемах данных"
                });
                break;

            case "trend_analysis":
                edgeCases.Add(new EdgeCase
                {
                    Code = "DATA_GAPS",
                    Description = "Могут быть пропуски в временном ряде",
                    Severity = EdgeCaseSeverity.Warning,
                    Mitigation = "Проверить непрерывность данных"
                });
                edgeCases.Add(new EdgeCase
                {
                    Code = "INSUFFICIENT_DATA",
                    Description = "Может быть недостаточно точек для анализа тренда",
                    Severity = EdgeCaseSeverity.Warning,
                    Mitigation = "Проверить количество строк в результате"
                });
                break;

            case "aggregation":
                edgeCases.Add(new EdgeCase
                {
                    Code = "NULL_VALUES",
                    Description = "Нулевые значения могут исказить агрегаты (AVG, SUM)",
                    Severity = EdgeCaseSeverity.Info,
                    Mitigation = "Использовать COALESCE или фильтрацию NULL"
                });
                break;

            case "data_query":
                edgeCases.Add(new EdgeCase
                {
                    Code = "LARGE_RESULT",
                    Description = "Результат может содержать много строк",
                    Severity = EdgeCaseSeverity.Info,
                    Mitigation = "LIMIT уже добавляется автоматически"
                });
                break;
        }

        // Common edge cases for any query involving groupBy
        if (!string.IsNullOrWhiteSpace(intent.GroupBy))
        {
            edgeCases.Add(new EdgeCase
            {
                Code = "NULL_GROUP_KEY",
                Description = $"Группировка по '{intent.GroupBy}' может содержать NULL-значения",
                Severity = EdgeCaseSeverity.Info,
                Mitigation = "NULL-группы будут показаны отдельно"
            });
        }

        // Suggest time period if trend/comparison without one
        if (intent.Type is "trend_analysis" or "comparison" && string.IsNullOrWhiteSpace(intent.TimePeriod))
        {
            suggestions.Add("Не указан временной период. Будет использован весь доступный диапазон данных.");
        }
    }

    private static PreflightReport BuildReport(
        List<string> blockers,
        List<string> warnings,
        List<string> suggestions,
        List<EdgeCase> edgeCases)
    {
        return new PreflightReport
        {
            CanProceed = blockers.Count == 0,
            Blockers = blockers,
            Warnings = warnings,
            Suggestions = suggestions,
            PredictedEdgeCases = edgeCases
        };
    }
}
