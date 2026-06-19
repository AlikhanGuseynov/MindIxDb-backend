using System.Text.Json;
using MindIxDb.Application.Orchestration;

public sealed class ResultInterpreter : IResultInterpreter
{
    private readonly IAiProviderFactory _aiFactory;
    private readonly IPromptBuilder _promptBuilder;

    public ResultInterpreter(IAiProviderFactory aiFactory, IPromptBuilder promptBuilder)
    {
        _aiFactory = aiFactory;
        _promptBuilder = promptBuilder;
    }

    public async Task<AgentStepObservation> InterpretAsync(
        AgentExecutionContext context,
        AgentExecutionStep step,
        AgentToolRequest request,
        string executionResult,
        CancellationToken ct)
    {
        var heuristic = BuildHeuristicObservation(step, executionResult, context.UserInput);
        try
        {
            var ai = _aiFactory.GetProvider(AiModel.Gpt41Mini);
            var prompt = _promptBuilder.BuildObservationPrompt(context.UserInput, step, request.Sql, executionResult);
            var raw = await ai.GenerateAnswerAsync(prompt, ct);
            var normalized = NormalizeJson(raw);
            using var doc = JsonDocument.Parse(normalized);
            return ParseObservation(doc.RootElement, heuristic, executionResult);
        }
        catch
        {
            return heuristic;
        }
    }

    public async Task<AgentStepObservation> InterpretReasoningStepAsync(
        AgentExecutionContext context,
        AgentExecutionStep step,
        CancellationToken ct)
    {
        var heuristic = new AgentStepObservation
        {
            StepId = step.Id,
            Outcome = "Success",
            Text = step.Goal,
            Findings = new List<string> { step.Goal },
            NextBestAction = "Continue the investigation plan.",
            InformationGain = 0.25,
            ConfidenceDelta = 0.0,
            ContradictionRisk = 0.0,
            ConfidenceScore = 0.45,
            Data = new
            {
                step.Type,
                step.Goal,
                Args = step.Args?.GetRawText()
            }
        };

        try
        {
            var ai = _aiFactory.GetProvider(AiModel.Gpt41Mini);
            var schema = await _promptBuilder.BuildSchemaDescription(context.ProjectId, context.DatabaseId, context.UserId);
            var prompt = _promptBuilder.BuildReasoningStepPrompt(
                context.UserInput,
                schema,
                step,
                context.Results.Values.ToArray(),
                context.Investigation);
            var raw = await ai.GenerateAnswerAsync(prompt, ct);
            var normalized = NormalizeJson(raw);
            using var doc = JsonDocument.Parse(normalized);
            return ParseObservation(doc.RootElement, heuristic, heuristic.Data);
        }
        catch
        {
            return heuristic;
        }
    }

    public async Task<string> BuildFinalAnswerAsync(
        AgentExecutionContext context,
        FinalAnswerPresentationContext presentationContext,
        CancellationToken ct)
    {
        var successfulObservations = context.Results.Values
            .Where(x => string.Equals(x.Outcome, "Success", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var answerObservations = successfulObservations.Length > 0
            ? successfulObservations
            : context.Results.Values.ToArray();

        if (answerObservations.Length == 0)
        {
            return presentationContext.ChartBuildFailed && presentationContext.HasVisibleFallbackArtifact
                ? BuildStructuredArtifactFallbackText(context.UserInput, presentationContext)
                : BuildNoReliableAnswerText(context.UserInput);
        }

        try
        {
            var ai = _aiFactory.GetProvider(AiModel.Gpt41Mini);
            var prompt = _promptBuilder.BuildFinalAnswerPrompt(
                context.UserInput,
                answerObservations,
                context.Investigation,
                presentationContext);
            var answer = await ai.GenerateAnswerAsync(prompt, ct);
            var finalAnswer = NormalizeAnswerLabel(string.IsNullOrWhiteSpace(answer)
                ? answerObservations.Last().Text ?? BuildNoReliableAnswerText(context.UserInput)
                : answer.Trim());

            if (ShouldUseChartFailureFallback(finalAnswer, presentationContext))
                return BuildStructuredArtifactFallbackText(context.UserInput, presentationContext);

            return ShouldSuppressTabularFinalAnswer(finalAnswer, presentationContext)
                ? BuildStructuredArtifactFallbackText(context.UserInput, presentationContext)
                : finalAnswer;
        }
        catch
        {
            var fallback = NormalizeAnswerLabel(answerObservations.Last().Text ?? BuildNoReliableAnswerText(context.UserInput));
            if (ShouldUseChartFailureFallback(fallback, presentationContext))
                return BuildStructuredArtifactFallbackText(context.UserInput, presentationContext);

            return ShouldSuppressTabularFinalAnswer(fallback, presentationContext)
                ? BuildStructuredArtifactFallbackText(context.UserInput, presentationContext)
                : fallback;
        }
    }

    private static string NormalizeAnswerLabel(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return text;

        // Схлопываем повторяющийся ярлык "Ответ:"/"Answer:" (модель иногда дублирует его).
        // Без якоря ^: ловим повтор даже при ведущем мусоре/разметке перед первым ярлыком.
        return System.Text.RegularExpressions.Regex.Replace(
            text.TrimStart(),
            @"((?:Ответ|Answer)\s*:\s*)(?:(?:Ответ|Answer)\s*:\s*)+",
            "$1",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    private static AgentStepObservation BuildHeuristicObservation(AgentExecutionStep step, string executionResult, string userInput)
    {
        var useRussian = ContainsCyrillic(userInput);
        try
        {
            using var doc = JsonDocument.Parse(executionResult);
            var root = doc.RootElement;
            var rowCount = root.TryGetProperty("rowCount", out var rowCountEl) && rowCountEl.ValueKind == JsonValueKind.Number
                ? rowCountEl.GetInt32()
                : 0;

            if (rowCount == 0)
            {
                return new AgentStepObservation
                {
                    StepId = step.Id,
                    Outcome = "Empty",
                    Text = useRussian
                        ? "\u0417\u0430\u043f\u0440\u043e\u0441 \u043d\u0435 \u0432\u0435\u0440\u043d\u0443\u043b \u0441\u0442\u0440\u043e\u043a \u0434\u043b\u044f \u044d\u0442\u043e\u0433\u043e \u0448\u0430\u0433\u0430."
                        : "The query returned no rows for this step.",
                    RetryRecommended = true,
                    ReplanRecommended = step.AttemptCount > 0,
                    RemainingUnknowns = new List<string> { useRussian ? "Нет данных для проверки этого шага." : "No data was returned for this analytical check." },
                    NextBestAction = useRussian ? "Расширить или пересобрать проверку." : "Broaden or revise the analytical check.",
                    InformationGain = 0.0,
                    ConfidenceDelta = -0.2,
                    ContradictionRisk = 0.0,
                    ConfidenceScore = 0.1,
                    Data = executionResult
                };
            }

            if (string.Equals(step.Type, "ProfileData", StringComparison.OrdinalIgnoreCase))
            {
                return BuildProfileDataObservation(step, executionResult, rowCount, useRussian);
            }

            if (string.Equals(step.Type, "TestHypothesis", StringComparison.OrdinalIgnoreCase))
            {
                return BuildTestHypothesisObservation(step, executionResult, rowCount, useRussian);
            }

            if (string.Equals(step.Type, "CompareSegments", StringComparison.OrdinalIgnoreCase))
            {
                return BuildCompareSegmentsObservation(step, executionResult, rowCount, useRussian);
            }

            if (string.Equals(step.Type, "InvestigateAnomaly", StringComparison.OrdinalIgnoreCase))
            {
                return BuildInvestigateAnomalyObservation(step, executionResult, rowCount, useRussian);
            }

            if (string.Equals(step.Type, "RootCauseAnalysis", StringComparison.OrdinalIgnoreCase))
            {
                return BuildRootCauseObservation(step, executionResult, rowCount, useRussian);
            }

            if (string.Equals(step.Type, "ValidateFinding", StringComparison.OrdinalIgnoreCase))
            {
                return BuildValidateFindingObservation(step, executionResult, rowCount, useRussian);
            }

            return new AgentStepObservation
            {
                StepId = step.Id,
                Outcome = "Success",
                Text = useRussian
                    ? $"\u0428\u0430\u0433 \u0432\u0435\u0440\u043d\u0443\u043b {rowCount} \u0441\u0442\u0440\u043e\u043a \u0434\u0430\u043d\u043d\u044b\u0445 \u043f\u0440\u043e\u0435\u043a\u0442\u0430."
                    : $"The step returned {rowCount} rows of project data.",
                Evidence = new List<string>
                {
                    useRussian ? $"Получено строк: {rowCount}." : $"Returned rows: {rowCount}."
                },
                Findings = new List<string>
                {
                    useRussian ? "Получен набор данных для дальнейшей аналитической проверки." : "A dataset is available for further analytical evaluation."
                },
                InformationGain = rowCount > 0 ? 0.45 : 0.0,
                ConfidenceDelta = rowCount > 0 ? 0.2 : -0.2,
                ContradictionRisk = 0.0,
                ConfidenceScore = rowCount > 0 ? 0.8 : 0.1,
                Data = executionResult
            };
        }
        catch
        {
            return new AgentStepObservation
            {
                StepId = step.Id,
                Outcome = "ExecutionFailed",
                Text = useRussian
                    ? "\u0420\u0435\u0437\u0443\u043b\u044c\u0442\u0430\u0442 \u0437\u0430\u043f\u0440\u043e\u0441\u0430 \u043d\u0435 \u0443\u0434\u0430\u043b\u043e\u0441\u044c \u0438\u043d\u0442\u0435\u0440\u043f\u0440\u0435\u0442\u0438\u0440\u043e\u0432\u0430\u0442\u044c."
                    : "The query result could not be interpreted.",
                RetryRecommended = true,
                ReplanRecommended = true,
                RemainingUnknowns = new List<string> { useRussian ? "Нужно заново получить интерпретируемый результат." : "A parseable result is needed before analysis can continue." },
                NextBestAction = useRussian ? "Пересобрать запрос или план проверки." : "Regenerate the query or replan the check.",
                InformationGain = 0.0,
                ConfidenceDelta = -0.4,
                ContradictionRisk = 0.0,
                ConfidenceScore = 0.0,
                Data = executionResult
            };
        }
    }

    private static AgentStepObservation BuildValidateFindingObservation(
        AgentExecutionStep step,
        string executionResult,
        int rowCount,
        bool useRussian)
    {
        var expectedEvidence = ReadStepArgString(step, "expectedEvidence");
        var evidence = new List<string>
        {
            useRussian
                ? $"Validation check вернул {rowCount} строк robustness/contradiction evidence."
                : $"Validation check returned {rowCount} rows of robustness/contradiction evidence."
        };

        if (!string.IsNullOrWhiteSpace(expectedEvidence))
            evidence.Add(useRussian ? $"Проверяемое evidence: {expectedEvidence}." : $"Evidence being validated: {expectedEvidence}.");

        return new AgentStepObservation
        {
            StepId = step.Id,
            Outcome = "Success",
            Text = useRussian
                ? "Проверка вывода выполнена; confidence можно повышать только если validation не нашла противоречий."
                : "Finding validation completed; confidence should increase only if no contradiction was found.",
            Evidence = evidence,
            Findings = new List<string>
            {
                useRussian
                    ? "Доступно validation evidence для проверки устойчивости вывода."
                    : "Validation evidence is available for checking finding robustness."
            },
            NextBestAction = useRussian
                ? "Если validation подтверждает вывод, синтезировать ответ; если нет — перепланировать или снизить confidence."
                : "If validation supports the finding, synthesize the answer; otherwise replan or lower confidence.",
            InformationGain = 0.7,
            ConfidenceDelta = 0.25,
            ContradictionRisk = 0.2,
            ConfidenceScore = 0.75,
            Data = executionResult
        };
    }

    private static AgentStepObservation BuildRootCauseObservation(
        AgentExecutionStep step,
        string executionResult,
        int rowCount,
        bool useRussian)
    {
        var metric = ReadStepArgString(step, "metric");
        var timeframe = ReadStepArgString(step, "timeframe");
        var evidence = new List<string>
        {
            useRussian
                ? $"Root-cause decomposition вернул {rowCount} строк driver evidence."
                : $"Root-cause decomposition returned {rowCount} rows of driver evidence."
        };

        if (!string.IsNullOrWhiteSpace(metric))
            evidence.Add(useRussian ? $"Метрика RCA: {metric}." : $"RCA metric: {metric}.");

        if (!string.IsNullOrWhiteSpace(timeframe))
            evidence.Add(useRussian ? $"Период RCA: {timeframe}." : $"RCA timeframe: {timeframe}.");

        return new AgentStepObservation
        {
            StepId = step.Id,
            Outcome = "Success",
            Text = useRussian
                ? "Root-cause анализ выполнен; следующий вывод должен выделить primary и secondary drivers и проверить главный драйвер."
                : "Root-cause analysis completed; the next conclusion should separate primary and secondary drivers and validate the primary driver.",
            Evidence = evidence,
            Findings = new List<string>
            {
                useRussian
                    ? "Доступно driver-level evidence для объяснения изменения метрики."
                    : "Driver-level evidence is available to explain the metric movement."
            },
            NextBestAction = useRussian
                ? "Проверить главный драйвер через независимую validation или contradiction check."
                : "Validate the primary driver with an independent validation or contradiction check.",
            InformationGain = 0.8,
            ConfidenceDelta = 0.25,
            ContradictionRisk = 0.15,
            ConfidenceScore = 0.75,
            Data = executionResult
        };
    }

    private static AgentStepObservation BuildInvestigateAnomalyObservation(
        AgentExecutionStep step,
        string executionResult,
        int rowCount,
        bool useRussian)
    {
        var metric = ReadStepArgString(step, "metric");
        var timeframe = ReadStepArgString(step, "timeframe");
        var evidence = new List<string>
        {
            useRussian
                ? $"Расследование аномалии вернуло {rowCount} строк baseline/deviation evidence."
                : $"Anomaly investigation returned {rowCount} rows of baseline/deviation evidence."
        };

        if (!string.IsNullOrWhiteSpace(metric))
            evidence.Add(useRussian ? $"Метрика аномалии: {metric}." : $"Anomaly metric: {metric}.");

        if (!string.IsNullOrWhiteSpace(timeframe))
            evidence.Add(useRussian ? $"Период аномалии: {timeframe}." : $"Anomaly timeframe: {timeframe}.");

        return new AgentStepObservation
        {
            StepId = step.Id,
            Outcome = "Success",
            Text = useRussian
                ? "Проверка аномалии выполнена; следующий вывод должен опираться на baseline, deviation и affected slices."
                : "Anomaly check completed; the next conclusion should use baseline, deviation, and affected slices.",
            Evidence = evidence,
            Findings = new List<string>
            {
                useRussian
                    ? "Доступно evidence для оценки baseline, отклонения и возможных affected segments."
                    : "Evidence is available for baseline, deviation, and possible affected segments."
            },
            NextBestAction = useRussian
                ? "Проверить, какие сегменты или факторы объясняют наибольшую часть отклонения."
                : "Check which segments or factors explain the largest share of the deviation.",
            InformationGain = 0.75,
            ConfidenceDelta = 0.22,
            ContradictionRisk = 0.15,
            ConfidenceScore = 0.72,
            Data = executionResult
        };
    }

    private static AgentStepObservation BuildCompareSegmentsObservation(
        AgentExecutionStep step,
        string executionResult,
        int rowCount,
        bool useRussian)
    {
        var segment = ReadStepArgString(step, "segment");
        var metric = ReadStepArgString(step, "metric");
        var timeframe = ReadStepArgString(step, "timeframe");
        var evidence = new List<string>
        {
            useRussian
                ? $"Сравнение вернуло {rowCount} строк по сегментам или периодам."
                : $"Segment comparison returned {rowCount} comparable rows."
        };

        if (!string.IsNullOrWhiteSpace(metric))
            evidence.Add(useRussian ? $"Метрика сравнения: {metric}." : $"Comparison metric: {metric}.");

        if (!string.IsNullOrWhiteSpace(segment))
            evidence.Add(useRussian ? $"Сегмент/измерение: {segment}." : $"Segment/dimension: {segment}.");

        if (!string.IsNullOrWhiteSpace(timeframe))
            evidence.Add(useRussian ? $"Период: {timeframe}." : $"Timeframe: {timeframe}.");

        return new AgentStepObservation
        {
            StepId = step.Id,
            Outcome = "Success",
            Text = useRussian
                ? "Сравнительный анализ выполнен; результат нужно интерпретировать по дельтам, долям и существенности различий."
                : "Comparative analysis completed; interpret the result by deltas, shares, and material differences.",
            Evidence = evidence,
            Findings = new List<string>
            {
                useRussian
                    ? "Доступна таблица сравнения для выявления материальных различий между сегментами или периодами."
                    : "A comparison table is available for identifying material differences across segments or periods."
            },
            NextBestAction = useRussian
                ? "Определить самый существенный сегмент и проверить, объясняет ли он основной вывод."
                : "Identify the most material segment and test whether it explains the main finding.",
            InformationGain = 0.7,
            ConfidenceDelta = 0.2,
            ContradictionRisk = 0.1,
            ConfidenceScore = 0.7,
            Data = executionResult
        };
    }

    private static AgentStepObservation BuildTestHypothesisObservation(
        AgentExecutionStep step,
        string executionResult,
        int rowCount,
        bool useRussian)
    {
        var hypothesis = ReadStepArgString(step, "hypothesis") ?? step.Goal;
        var expectedEvidence = ReadStepArgString(step, "expectedEvidence");
        var evidence = new List<string>
        {
            useRussian
                ? $"Проверка гипотезы вернула {rowCount} строк данных."
                : $"Hypothesis test returned {rowCount} rows of evidence."
        };

        if (!string.IsNullOrWhiteSpace(expectedEvidence))
        {
            evidence.Add(useRussian
                ? $"Ожидаемое evidence: {expectedEvidence}."
                : $"Expected evidence: {expectedEvidence}.");
        }

        return new AgentStepObservation
        {
            StepId = step.Id,
            Outcome = "Success",
            Text = useRussian
                ? "Гипотеза получила проверяемое evidence; статус нужно уточнять по интерпретации результата."
                : "The hypothesis now has testable evidence; interpret the result before treating it as a finding.",
            Hypothesis = hypothesis,
            HypothesisStatus = "Testing",
            Evidence = evidence,
            Findings = new List<string>
            {
                useRussian
                    ? "Получено evidence для проверки конкретной гипотезы."
                    : "Evidence was collected for a specific hypothesis."
            },
            NextBestAction = useRussian
                ? "Интерпретировать evidence и при необходимости проверить альтернативную гипотезу."
                : "Interpret the evidence and test an alternative hypothesis if needed.",
            InformationGain = 0.7,
            ConfidenceDelta = 0.2,
            ContradictionRisk = 0.15,
            ConfidenceScore = 0.7,
            Data = executionResult
        };
    }

    private static AgentStepObservation BuildProfileDataObservation(
        AgentExecutionStep step,
        string executionResult,
        int rowCount,
        bool useRussian)
    {
        var columnNames = ReadColumnNames(executionResult);
        var evidence = new List<string>
        {
            useRussian
                ? $"Профилирование вернуло {rowCount} строк проверок качества и покрытия данных."
                : $"ProfileData returned {rowCount} data-quality and coverage checks."
        };

        if (columnNames.Count > 0)
        {
            evidence.Add(useRussian
                ? $"Поля результата профилирования: {string.Join(", ", columnNames)}."
                : $"Profile result columns: {string.Join(", ", columnNames)}.");
        }

        return new AgentStepObservation
        {
            StepId = step.Id,
            Outcome = "Success",
            Text = useRussian
                ? "Профилирование данных выполнено; результат нужно использовать как ограничение для последующих выводов."
                : "Data profiling completed; use the result as a constraint on later findings.",
            Evidence = evidence,
            Findings = new List<string>
            {
                useRussian
                    ? "Доступен профиль покрытия, качества или гранулярности данных для дальнейшего анализа."
                    : "A coverage, quality, or grain profile is available for the investigation."
            },
            NextBestAction = useRussian
                ? "Продолжить проверку гипотез с учетом найденных ограничений данных."
                : "Continue hypothesis testing while respecting the discovered data limitations.",
            InformationGain = 0.65,
            ConfidenceDelta = 0.15,
            ContradictionRisk = 0.1,
            ConfidenceScore = 0.65,
            Data = executionResult
        };
    }

    private static List<string> ReadColumnNames(string executionResult)
    {
        try
        {
            using var doc = JsonDocument.Parse(executionResult);
            var root = doc.RootElement;
            if (!root.TryGetProperty("columns", out var columnsEl) || columnsEl.ValueKind != JsonValueKind.Array)
                return new List<string>();

            return columnsEl
                .EnumerateArray()
                .Select(column => column.ValueKind == JsonValueKind.String
                    ? column.GetString()
                    : column.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
                        ? nameEl.GetString()
                        : null)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name!)
                .ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    private static string? ReadStepArgString(AgentExecutionStep step, string propertyName)
    {
        if (!step.Args.HasValue)
            return null;

        var args = step.Args.Value;
        return args.ValueKind == JsonValueKind.Object &&
               args.TryGetProperty(propertyName, out var element) &&
               element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;
    }

    private static AgentStepObservation ParseObservation(JsonElement root, AgentStepObservation fallback, object? data)
    {
        return new AgentStepObservation
        {
            StepId = fallback.StepId,
            Outcome = ReadString(root, "outcome") ?? fallback.Outcome,
            Text = ReadString(root, "text") ?? fallback.Text,
            Hypothesis = ReadString(root, "hypothesis") ?? fallback.Hypothesis,
            Hypotheses = ReadStringList(root, "hypotheses", fallback.Hypotheses),
            HypothesisStatus = ReadString(root, "hypothesisStatus") ?? fallback.HypothesisStatus,
            Findings = ReadStringList(root, "findings", fallback.Findings),
            Evidence = ReadStringList(root, "evidence", fallback.Evidence),
            Assumptions = ReadStringList(root, "assumptions", fallback.Assumptions),
            Contradictions = ReadStringList(root, "contradictions", fallback.Contradictions),
            RemainingUnknowns = ReadStringList(root, "remainingUnknowns", fallback.RemainingUnknowns),
            NextBestAction = ReadString(root, "nextBestAction") ?? fallback.NextBestAction,
            RetryRecommended = ReadBool(root, "retryRecommended", fallback.RetryRecommended),
            ReplanRecommended = ReadBool(root, "replanRecommended", fallback.ReplanRecommended),
            NeedsClarification = ReadBool(root, "needsClarification", fallback.NeedsClarification),
            ClarificationQuestion = ReadString(root, "clarificationQuestion") ?? fallback.ClarificationQuestion,
            AnswerReady = ReadBool(root, "answerReady", fallback.AnswerReady),
            InformationGain = ReadDouble(root, "informationGain", fallback.InformationGain),
            ConfidenceDelta = ReadDouble(root, "confidenceDelta", fallback.ConfidenceDelta),
            ContradictionRisk = ReadDouble(root, "contradictionRisk", fallback.ContradictionRisk),
            ConfidenceScore = ReadDouble(root, "confidenceScore", fallback.ConfidenceScore),
            Data = data
        };
    }

    private static string? ReadString(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var element))
            return null;

        if (element.ValueKind == JsonValueKind.Null)
            return null;

        return element.ValueKind == JsonValueKind.String ? element.GetString() : null;
    }

    private static bool ReadBool(JsonElement root, string propertyName, bool fallback)
    {
        if (!root.TryGetProperty(propertyName, out var element))
            return fallback;

        return element.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => fallback
        };
    }

    private static double? ReadDouble(JsonElement root, string propertyName, double? fallback)
    {
        if (!root.TryGetProperty(propertyName, out var element) || element.ValueKind != JsonValueKind.Number)
            return fallback;

        return element.GetDouble();
    }

    private static List<string> ReadStringList(JsonElement root, string propertyName, List<string> fallback)
    {
        if (!root.TryGetProperty(propertyName, out var element) || element.ValueKind != JsonValueKind.Array)
            return fallback;

        return element
            .EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString())
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!)
            .ToList();
    }

    private static string BuildNoReliableAnswerText(string userInput)
    {
        return ContainsCyrillic(userInput)
            ? "\u041d\u0435 \u0443\u0434\u0430\u043b\u043e\u0441\u044c \u043f\u043e\u043b\u0443\u0447\u0438\u0442\u044c \u043d\u0430\u0434\u0435\u0436\u043d\u044b\u0439 \u043e\u0442\u0432\u0435\u0442 \u043d\u0430 \u043e\u0441\u043d\u043e\u0432\u0435 \u0434\u043e\u0441\u0442\u0443\u043f\u043d\u044b\u0445 \u0434\u0430\u043d\u043d\u044b\u0445 \u043f\u0440\u043e\u0435\u043a\u0442\u0430."
            : "A reliable answer could not be produced from the available project data.";
    }

    private static bool ShouldSuppressTabularFinalAnswer(
        string answer,
        FinalAnswerPresentationContext presentationContext)
    {
        return presentationContext.HasVisibleStructuredArtifact && LooksLikeMarkdownTable(answer);
    }

    private static bool LooksLikeMarkdownTable(string answer)
    {
        var lines = answer
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToArray();

        var pipeRowCount = lines.Count(line => line.Count(c => c == '|') >= 2);
        if (pipeRowCount >= 2)
            return true;

        if (answer.Count(c => c == '|') >= 6)
            return true;

        return lines.Any(line =>
            line.Contains('|') &&
            line.Contains("---", StringComparison.Ordinal));
    }

    private static string BuildStructuredArtifactFallbackText(
        string userInput,
        FinalAnswerPresentationContext presentationContext)
    {
        var useRussian = ContainsCyrillic(userInput);
        var artifactKind = presentationContext.PrimaryArtifactKind;
        var chartFailureReason = presentationContext.ChartFailureReason;

        if (useRussian)
        {
            if (presentationContext.UserAskedForChart &&
                presentationContext.ChartBuildFailed &&
                presentationContext.HasVisibleFallbackArtifact)
            {
                return string.IsNullOrWhiteSpace(chartFailureReason)
                    ? "\u0413\u0440\u0430\u0444\u0438\u043a \u043d\u0435 \u0443\u0434\u0430\u043b\u043e\u0441\u044c \u043f\u043e\u0441\u0442\u0440\u043e\u0438\u0442\u044c. \u041f\u043e\u0434\u0433\u043e\u0442\u043e\u0432\u043b\u0435\u043d\u043d\u044b\u0435 \u0434\u0430\u043d\u043d\u044b\u0435 \u043f\u043e\u043a\u0430\u0437\u0430\u043d\u044b \u0432 \u0442\u0430\u0431\u043b\u0438\u0446\u0435."
                    : $"\u0413\u0440\u0430\u0444\u0438\u043a \u043d\u0435 \u0443\u0434\u0430\u043b\u043e\u0441\u044c \u043f\u043e\u0441\u0442\u0440\u043e\u0438\u0442\u044c: {ShortenReason(chartFailureReason)}. \u041f\u043e\u0434\u0433\u043e\u0442\u043e\u0432\u043b\u0435\u043d\u043d\u044b\u0435 \u0434\u0430\u043d\u043d\u044b\u0435 \u043f\u043e\u043a\u0430\u0437\u0430\u043d\u044b \u0432 \u0442\u0430\u0431\u043b\u0438\u0446\u0435.";
            }

            return string.Equals(artifactKind, "chart", StringComparison.OrdinalIgnoreCase)
                ? "\u0413\u0440\u0430\u0444\u0438\u043a \u0441 \u0440\u0435\u0437\u0443\u043b\u044c\u0442\u0430\u0442\u043e\u043c \u043f\u043e\u0441\u0442\u0440\u043e\u0435\u043d. \u0420\u0430\u0441\u0447\u0435\u0442 \u0432\u044b\u043f\u043e\u043b\u043d\u0435\u043d \u043f\u043e \u0434\u043e\u0441\u0442\u0443\u043f\u043d\u044b\u043c \u0434\u0430\u043d\u043d\u044b\u043c; \u0434\u0435\u0442\u0430\u043b\u0438 \u043f\u0440\u043e\u043c\u0435\u0436\u0443\u0442\u043e\u0447\u043d\u044b\u0445 \u0448\u0430\u0433\u043e\u0432 \u0434\u043e\u0441\u0442\u0443\u043f\u043d\u044b \u0432 \"\u0428\u0430\u0433\u0430\u0445 \u0430\u043d\u0430\u043b\u0438\u0437\u0430\"."
                : "\u0422\u0430\u0431\u043b\u0438\u0446\u0430 \u0441 \u0440\u0435\u0437\u0443\u043b\u044c\u0442\u0430\u0442\u043e\u043c \u043f\u043e\u0441\u0442\u0440\u043e\u0435\u043d\u0430. \u0420\u0430\u0441\u0447\u0435\u0442 \u0432\u044b\u043f\u043e\u043b\u043d\u0435\u043d \u043f\u043e \u0434\u043e\u0441\u0442\u0443\u043f\u043d\u044b\u043c \u0434\u0430\u043d\u043d\u044b\u043c; \u0434\u0435\u0442\u0430\u043b\u0438 \u043f\u0440\u043e\u043c\u0435\u0436\u0443\u0442\u043e\u0447\u043d\u044b\u0445 \u0448\u0430\u0433\u043e\u0432 \u0434\u043e\u0441\u0442\u0443\u043f\u043d\u044b \u0432 \"\u0428\u0430\u0433\u0430\u0445 \u0430\u043d\u0430\u043b\u0438\u0437\u0430\".";
        }

        if (presentationContext.UserAskedForChart &&
            presentationContext.ChartBuildFailed &&
            presentationContext.HasVisibleFallbackArtifact)
        {
            return string.IsNullOrWhiteSpace(chartFailureReason)
                ? "The chart could not be built. The prepared data is shown in the table."
                : $"The chart could not be built: {ShortenReason(chartFailureReason)}. The prepared data is shown in the table.";
        }

        return string.Equals(artifactKind, "chart", StringComparison.OrdinalIgnoreCase)
            ? "The result chart has been built. The calculation uses the available data; intermediate details are available in Analysis steps."
            : "The result table has been built. The calculation uses the available data; intermediate details are available in Analysis steps.";
    }

    private static bool ShouldUseChartFailureFallback(
        string answer,
        FinalAnswerPresentationContext presentationContext)
    {
        if (!presentationContext.UserAskedForChart ||
            !presentationContext.ChartBuildFailed ||
            !presentationContext.HasVisibleFallbackArtifact)
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(answer) || LooksLikeGenericNoReliableAnswer(answer);
    }

    private static bool LooksLikeGenericNoReliableAnswer(string answer)
    {
        var normalized = answer.Trim().ToLowerInvariant();
        return normalized.Contains("reliable answer could not be produced") ||
               normalized.Contains("\u043d\u0435 \u0443\u0434\u0430\u043b\u043e\u0441\u044c \u043f\u043e\u043b\u0443\u0447\u0438\u0442\u044c \u043d\u0430\u0434\u0435\u0436\u043d\u044b\u0439 \u043e\u0442\u0432\u0435\u0442");
    }

    private static string ShortenReason(string reason)
    {
        var cleaned = reason.Trim().TrimEnd('.', ';');
        return cleaned.Length <= 160 ? cleaned : cleaned[..157] + "...";
    }

    private static bool ContainsCyrillic(string text)
    {
        return text.Any(c => c >= '\u0400' && c <= '\u04FF');
    }

    private static string NormalizeJson(string raw)
    {
        var trimmed = raw.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
            return trimmed;

        var lines = trimmed
            .Split('\n')
            .Where(line => !line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            .ToArray();
        return string.Join('\n', lines).Trim();
    }
}
