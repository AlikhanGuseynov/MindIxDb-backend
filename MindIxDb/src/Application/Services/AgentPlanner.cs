using System.Text.Json;
using MindIxDb.Application.Orchestration;

public sealed class AgentPlanner : IAgentPlanner
{
    private readonly IAiProviderFactory _aiFactory;
    private readonly IAnalyticalMemoryService _analyticalMemoryService;
    private readonly IChatSummaryService _chatSummaryService;
    private readonly IPromptBuilder _promptBuilder;

    public AgentPlanner(
        IAiProviderFactory aiFactory,
        IAnalyticalMemoryService analyticalMemoryService,
        IChatSummaryService chatSummaryService,
        IPromptBuilder promptBuilder)
    {
        _aiFactory = aiFactory;
        _analyticalMemoryService = analyticalMemoryService;
        _chatSummaryService = chatSummaryService;
        _promptBuilder = promptBuilder;
    }

    public async Task<AgentExecutionPlan> CreateInitialPlanAsync(AgentExecutionContext context, CancellationToken ct)
    {
        var ai = _aiFactory.GetProvider(AiModel.Gpt41Mini);
        var intro = _promptBuilder.BuildIntro();
        var schema = await _promptBuilder.BuildSchemaDescription(context.ProjectId, context.DatabaseId, context.UserId);
        var chatSummary = await _chatSummaryService.GetSummaryAsync(context.ChatId, ct);
        var sessionContext = await _chatSummaryService.GetStructuredSessionContextAsync(context.ChatId, ct);
        // Внутрисессионная память: текстовый summary + структурные факты прошлых ходов (метрика, вопрос, цель).
        var dialogContext = string.IsNullOrWhiteSpace(sessionContext)
            ? chatSummary
            : string.IsNullOrWhiteSpace(chatSummary)
                ? sessionContext
                : $"{sessionContext}\n{chatSummary}";
        var analyticalMemory = await LoadPlanningMemoryAsync(context, ct);
        var prompt = _promptBuilder.BuildAgentPlanPrompt(
            context.UserInput,
            intro,
            schema,
            "Read-only workflow. Use safe, project-scoped analysis steps only.",
            dialogContext,
            analyticalMemory,
            availableDatasets: null,
            planningIssue: null);

        var raw = await ai.GenerateAnswerAsync(prompt, ct);
        return ParsePlan(raw, 1);
    }

    public async Task<AgentExecutionPlan> RefinePlanAsync(AgentExecutionContext context, string reason, CancellationToken ct)
    {
        var ai = _aiFactory.GetProvider(AiModel.Gpt41Mini);
        var intro = _promptBuilder.BuildIntro();
        var schema = await _promptBuilder.BuildSchemaDescription(context.ProjectId, context.DatabaseId, context.UserId);
        var analyticalMemory = await LoadPlanningMemoryAsync(context, ct);
        var observationJson = JsonSerializer.Serialize(context.Results.Values.Select(x => new
        {
            x.StepId,
            x.Outcome,
            x.Text,
            x.Hypothesis,
            x.HypothesisStatus,
            x.Findings,
            x.Evidence,
            x.Assumptions,
            x.Contradictions,
            x.RemainingUnknowns,
            x.NextBestAction,
            x.RetryRecommended,
            x.ReplanRecommended,
            x.NeedsClarification,
            x.AnswerReady,
            x.InformationGain,
            x.ContradictionRisk,
            x.ConfidenceScore
        }));
        var analyticalContextJson = JsonSerializer.Serialize(new
        {
            Investigation = context.Investigation,
            Observations = JsonSerializer.Deserialize<object>(observationJson)
        });
        var priorPlanJson = JsonSerializer.Serialize(context.Plan);
        var prompt = _promptBuilder.BuildAgentPlanPrompt(
                         context.UserInput,
                         intro,
                         schema,
                         $"Refine the plan based on this issue: {reason}",
                         analyticalContextJson,
                         analyticalMemory,
                         context.ResultDatasets.Values.ToArray(),
                         reason)
                     + $"\nPRIOR PLAN JSON:\n{priorPlanJson}";

        var raw = await ai.GenerateAnswerAsync(prompt, ct);
        return ParsePlan(raw, (context.Plan?.Revision ?? 1) + 1);
    }

    private async Task<IReadOnlyList<AnalyticalMemoryContextItem>> LoadPlanningMemoryAsync(
        AgentExecutionContext context,
        CancellationToken ct)
    {
        return await _analyticalMemoryService.GetRelevantMemoryAsync(
            new AnalyticalMemoryQuery(
                context.ProjectId,
                context.DatabaseId,
                context.UserId,
                context.ChatId,
                context.UserInput,
                AnalyticalMemoryCategories.PlanningDefaults,
                Limit: 12),
            ct);
    }

    private static AgentExecutionPlan ParsePlan(string raw, int revision)
    {
        var normalized = NormalizeJson(raw);
        try
        {
            using var doc = JsonDocument.Parse(normalized);
            var root = doc.RootElement;
            var summary = root.TryGetProperty("summary", out var summaryEl) ? summaryEl.GetString() ?? string.Empty : string.Empty;
            var version = root.TryGetProperty("version", out var versionEl) ? versionEl.GetString() ?? "1.0" : "1.0";
            var investigationGoal = root.TryGetProperty("investigationGoal", out var investigationGoalEl)
                ? investigationGoalEl.GetString()
                : null;
            var businessQuestion = root.TryGetProperty("businessQuestion", out var businessQuestionEl)
                ? businessQuestionEl.GetString()
                : null;
            var metricDefinition = root.TryGetProperty("metricDefinition", out var metricDefinitionEl)
                ? metricDefinitionEl.GetString()
                : null;
            var assumptions = ReadStringArray(root, "assumptions");
            var ambiguityRisks = ReadStringArray(root, "ambiguityRisks");
            var validationStrategy = root.TryGetProperty("validationStrategy", out var validationStrategyEl)
                ? validationStrategyEl.GetString()
                : null;
            var clarificationPolicy = ReadClarificationPolicy(root);
            var stopCriteria = ReadStopCriteria(root);

            var steps = new List<AgentExecutionStep>();
            if (root.TryGetProperty("steps", out var stepsEl) && stepsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var stepEl in stepsEl.EnumerateArray())
                {
                    var stepType = stepEl.TryGetProperty("type", out var typeEl) ? typeEl.GetString() ?? "Analyze" : "Analyze";
                    var id = stepEl.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? $"s{steps.Count + 1}" : $"s{steps.Count + 1}";
                    var title = stepEl.TryGetProperty("title", out var titleEl) ? titleEl.GetString() ?? id : id;
                    var goal = stepEl.TryGetProperty("goal", out var goalEl) ? goalEl.GetString() ?? title : title;
                    var dependsOn = stepEl.TryGetProperty("dependsOn", out var dependsOnEl) && dependsOnEl.ValueKind == JsonValueKind.Array
                        ? dependsOnEl.EnumerateArray().Select(x => x.GetString()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).ToList()
                        : new List<string>();
                    var args = stepEl.TryGetProperty("args", out var argsEl) ? argsEl.Clone() : (JsonElement?)null;
                    var metadata = ReadMetadata(stepEl);

                    steps.Add(new AgentExecutionStep
                    {
                        Id = id,
                        Title = title,
                        Type = stepType,
                        Goal = goal,
                        DependsOn = dependsOn,
                        Args = args,
                        ToolKind = MapToolKind(stepType),
                        Metadata = metadata
                    });
                }
            }

            if (!steps.Any(x => IsTerminalStep(x.Type)))
            {
                steps.Add(new AgentExecutionStep
                {
                    Id = $"s{steps.Count + 1}",
                    Title = "Answer the user",
                    Type = "Answer",
                    Goal = "Provide the final grounded answer for the user",
                    DependsOn = steps.Select(x => x.Id).ToList(),
                    ToolKind = "DirectAnswer",
                    Metadata = new Dictionary<string, string?> { ["analyticalPurpose"] = "synthesize", ["presentationMode"] = "final" }
                });
            }

            var plan = new AgentExecutionPlan
            {
                Revision = revision,
                Summary = string.IsNullOrWhiteSpace(summary) ? "Agent query plan" : summary,
                Version = version,
                InvestigationGoal = investigationGoal,
                BusinessQuestion = businessQuestion,
                MetricDefinition = metricDefinition,
                Assumptions = assumptions,
                AmbiguityRisks = ambiguityRisks,
                ValidationStrategy = validationStrategy,
                ClarificationPolicy = clarificationPolicy,
                StopCriteria = stopCriteria,
                Steps = steps,
                Status = "Planned"
            };

            ValidatePlan(plan);
            plan.Score = ScorePlan(plan);
            return plan;
        }
        catch
        {
            return BuildFallbackPlan(revision);
        }
    }

    private static AgentExecutionPlan BuildFallbackPlan(int revision)
    {
        var plan = new AgentExecutionPlan
        {
            Revision = revision,
            Summary = "Fallback plan",
            InvestigationGoal = "Answer the user's data question with grounded evidence.",
            BusinessQuestion = "User data question",
            Assumptions = new List<string> { "Fallback plan used because the model returned an invalid investigation plan." },
            ValidationStrategy = "Use the minimum safe evidence path and avoid unsupported claims.",
            ClarificationPolicy = new AgentClarificationPolicy
            {
                ShouldAskUser = false,
                SafeAssumptions = new List<string> { "Use the safest project-scoped interpretation unless evidence shows the question is unanswerable." }
            },
            StopCriteria = new AgentPlanStopCriteria
            {
                EnoughEvidence = "A direct evidence query and grounded final answer are available.",
                MustNotAnswerIf = new List<string> { "No relevant project data can be retrieved." },
                RequiredChecks = new List<string> { "clarify_or_assume", "evidence_query", "grounded_answer" }
            },
            Steps = new List<AgentExecutionStep>
            {
                new()
                {
                    Id = "s1",
                    Title = "Define analysis assumptions",
                    Type = "ClarifyOrAssume",
                    Goal = "Frame the question and record safe assumptions before querying",
                    ToolKind = "Reasoning",
                    Metadata = new Dictionary<string, string?> { ["analyticalPurpose"] = "frame", ["presentationMode"] = "collapsed" }
                },
                new()
                {
                    Id = "s2",
                    Title = "Retrieve relevant project evidence",
                    Type = "TestHypothesis",
                    Goal = "Find the most relevant project evidence for the user's question",
                    DependsOn = new List<string> { "s1" },
                    ToolKind = "SqlExecution",
                    Metadata = new Dictionary<string, string?> { ["analyticalPurpose"] = "test", ["hypothesisId"] = "h1", ["presentationMode"] = "collapsed" }
                },
                new()
                {
                    Id = "s3",
                    Title = "Answer the user",
                    Type = "Answer",
                    Goal = "Provide the final grounded answer for the user",
                    DependsOn = new List<string> { "s2" },
                    ToolKind = "DirectAnswer",
                    Metadata = new Dictionary<string, string?> { ["analyticalPurpose"] = "synthesize", ["presentationMode"] = "final" }
                }
            }
        };

        plan.Score = ScorePlan(plan);
        return plan;
    }

    private static List<string> ReadStringArray(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var element) || element.ValueKind != JsonValueKind.Array)
            return new List<string>();

        return element
            .EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString())
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!)
            .ToList();
    }

    private static AgentPlanStopCriteria ReadStopCriteria(JsonElement root)
    {
        if (!root.TryGetProperty("stopCriteria", out var stopEl) || stopEl.ValueKind != JsonValueKind.Object)
            return new AgentPlanStopCriteria();

        return new AgentPlanStopCriteria
        {
            EnoughEvidence = stopEl.TryGetProperty("enoughEvidence", out var enoughEl) && enoughEl.ValueKind == JsonValueKind.String
                ? enoughEl.GetString() ?? string.Empty
                : string.Empty,
            MustNotAnswerIf = ReadStringArray(stopEl, "mustNotAnswerIf"),
            RequiredChecks = ReadStringArray(stopEl, "requiredChecks")
        };
    }

    private static AgentClarificationPolicy ReadClarificationPolicy(JsonElement root)
    {
        if (!root.TryGetProperty("clarificationPolicy", out var policyEl) || policyEl.ValueKind != JsonValueKind.Object)
        {
            return new AgentClarificationPolicy
            {
                SafeAssumptions = ReadStringArray(root, "assumptions"),
                HighImpactAmbiguities = ReadStringArray(root, "ambiguityRisks")
            };
        }

        return new AgentClarificationPolicy
        {
            ShouldAskUser = policyEl.TryGetProperty("shouldAskUser", out var shouldAskEl) &&
                            shouldAskEl.ValueKind == JsonValueKind.True,
            ClarificationQuestion = policyEl.TryGetProperty("clarificationQuestion", out var questionEl) &&
                                    questionEl.ValueKind == JsonValueKind.String
                ? questionEl.GetString()
                : null,
            HighImpactAmbiguities = ReadStringArray(policyEl, "highImpactAmbiguities"),
            SafeAssumptions = ReadStringArray(policyEl, "safeAssumptions")
        };
    }

    private static Dictionary<string, string?> ReadMetadata(JsonElement stepEl)
    {
        var metadata = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (!stepEl.TryGetProperty("metadata", out var metadataEl) || metadataEl.ValueKind != JsonValueKind.Object)
            return metadata;

        foreach (var property in metadataEl.EnumerateObject())
        {
            metadata[property.Name] = property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString(),
                JsonValueKind.Array => string.Join(",", property.Value.EnumerateArray()
                    .Where(item => item.ValueKind == JsonValueKind.String)
                    .Select(item => item.GetString())
                    .Where(value => !string.IsNullOrWhiteSpace(value))),
                JsonValueKind.Null => null,
                _ => property.Value.GetRawText()
            };
        }

        return metadata;
    }

    private static void ValidatePlan(AgentExecutionPlan plan)
    {
        if (plan.Steps.Count == 0)
            throw new InvalidOperationException("Agent plan must include at least one step.");

        if (string.IsNullOrWhiteSpace(plan.StopCriteria.EnoughEvidence) ||
            plan.StopCriteria.RequiredChecks.Count == 0)
        {
            throw new InvalidOperationException("Agent plan must include usable stop criteria.");
        }

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var step in plan.Steps)
        {
            if (string.IsNullOrWhiteSpace(step.Id) || !ids.Add(step.Id))
                throw new InvalidOperationException("Agent plan contains missing or duplicate step ids.");

            if (!IsAllowedStepType(step.Type))
                throw new InvalidOperationException($"Agent plan contains unsupported step type '{step.Type}'.");

            if (string.IsNullOrWhiteSpace(step.Goal))
                throw new InvalidOperationException($"Agent step '{step.Id}' is missing a goal.");

            if (!step.Metadata.TryGetValue("analyticalPurpose", out var analyticalPurpose) ||
                string.IsNullOrWhiteSpace(analyticalPurpose))
            {
                throw new InvalidOperationException($"Agent step '{step.Id}' is missing metadata.analyticalPurpose.");
            }
        }

        foreach (var step in plan.Steps)
        {
            foreach (var dependency in step.DependsOn)
            {
                if (!ids.Contains(dependency))
                    throw new InvalidOperationException($"Agent step '{step.Id}' depends on unknown step '{dependency}'.");
            }
        }
    }

    private static AgentPlanScore ScorePlan(AgentExecutionPlan plan)
    {
        var stepTypes = plan.Steps.Select(step => step.Type).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hasMetricDefinition = !string.IsNullOrWhiteSpace(plan.MetricDefinition) || stepTypes.Contains("DefineMetric");
        var hasProfile = stepTypes.Contains("ProfileData");
        var hasHypotheses = stepTypes.Contains("GenerateHypotheses") || plan.Steps.Any(step =>
            step.Metadata.TryGetValue("hypothesisId", out var hypothesisId) &&
            !string.IsNullOrWhiteSpace(hypothesisId));
        var hasEvidence = plan.Steps.Any(step =>
            string.Equals(MapToolKind(step.Type), "SqlExecution", StringComparison.OrdinalIgnoreCase));
        var hasValidation = stepTypes.Contains("ValidateFinding") ||
                            !string.IsNullOrWhiteSpace(plan.ValidationStrategy) ||
                            plan.StopCriteria.RequiredChecks.Any(check =>
                                check.Contains("valid", StringComparison.OrdinalIgnoreCase) ||
                                check.Contains("contradiction", StringComparison.OrdinalIgnoreCase));
        var hasSynthesis = stepTypes.Contains("SynthesizeFindings") || stepTypes.Contains("Answer");
        var hasStopCriteria = !string.IsNullOrWhiteSpace(plan.StopCriteria.EnoughEvidence) &&
                              plan.StopCriteria.RequiredChecks.Count > 0;

        var score = new AgentPlanScore
        {
            IntentCoverage = HasIntentCoverage(plan, hasMetricDefinition) ? 1.0 : 0.4,
            DataProfilingCoverage = hasProfile ? 1.0 : 0.35,
            HypothesisCoverage = hasHypotheses ? 1.0 : 0.45,
            EvidenceCoverage = hasEvidence ? 1.0 : 0.25,
            ValidationCoverage = hasValidation && hasStopCriteria ? 1.0 : hasValidation ? 0.65 : 0.25,
            SynthesisCoverage = hasSynthesis ? 1.0 : 0.0
        };

        score.Overall = Math.Round(
            score.IntentCoverage * 0.2 +
            score.DataProfilingCoverage * 0.15 +
            score.HypothesisCoverage * 0.2 +
            score.EvidenceCoverage * 0.2 +
            score.ValidationCoverage * 0.15 +
            score.SynthesisCoverage * 0.1,
            3);

        AddScoreFinding(score.Strengths, hasMetricDefinition, "Metric definition is explicit or planned.");
        AddScoreFinding(score.Weaknesses, !hasMetricDefinition, "Metric definition is missing or implicit.");
        AddScoreFinding(score.Strengths, hasProfile, "Plan includes data profiling.");
        AddScoreFinding(score.Weaknesses, !hasProfile, "Plan may trust data without profiling.");
        AddScoreFinding(score.Strengths, hasHypotheses, "Plan includes hypothesis handling.");
        AddScoreFinding(score.Weaknesses, !hasHypotheses, "Plan has weak hypothesis coverage.");
        AddScoreFinding(score.Strengths, hasValidation, "Plan includes validation or contradiction policy.");
        AddScoreFinding(score.Weaknesses, !hasValidation, "Plan lacks explicit validation before final answer.");
        AddScoreFinding(score.Strengths, hasStopCriteria, "Plan defines stop criteria.");
        AddScoreFinding(score.Weaknesses, !hasStopCriteria, "Plan lacks sufficient stop criteria.");

        return score;
    }

    private static bool HasIntentCoverage(AgentExecutionPlan plan, bool hasMetricDefinition)
    {
        return !string.IsNullOrWhiteSpace(plan.InvestigationGoal) &&
               !string.IsNullOrWhiteSpace(plan.BusinessQuestion) &&
               (!string.IsNullOrWhiteSpace(plan.MetricDefinition) || hasMetricDefinition || plan.Assumptions.Count > 0);
    }

    private static void AddScoreFinding(List<string> target, bool condition, string finding)
    {
        if (condition)
            target.Add(finding);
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

    private static string MapToolKind(string stepType)
    {
        return stepType.ToLowerInvariant() switch
        {
            "retrieve" => "SqlExecution",
            "aggregate" => "SqlExecution",
            "analyze" => "SqlExecution",
            "clarifyorassume" => "Reasoning",
            "definemetric" => "Reasoning",
            "generatehypotheses" => "Reasoning",
            "synthesizefindings" => "DirectAnswer",
            "profiledata" => "SqlExecution",
            "testhypothesis" => "SqlExecution",
            "comparesegments" => "SqlExecution",
            "investigateanomaly" => "SqlExecution",
            "rootcauseanalysis" => "SqlExecution",
            "validatefinding" => "SqlExecution",
            "buildchart" => "Chart",
            "summarize" => "DirectAnswer",
            "answer" => "DirectAnswer",
            _ => "SqlExecution"
        };
    }

    private static bool IsAllowedStepType(string stepType)
    {
        return stepType.ToLowerInvariant() switch
        {
            "retrieve" => true,
            "aggregate" => true,
            "analyze" => true,
            "clarifyorassume" => true,
            "definemetric" => true,
            "generatehypotheses" => true,
            "synthesizefindings" => true,
            "profiledata" => true,
            "testhypothesis" => true,
            "comparesegments" => true,
            "investigateanomaly" => true,
            "rootcauseanalysis" => true,
            "validatefinding" => true,
            "buildchart" => true,
            "summarize" => true,
            "answer" => true,
            _ => false
        };
    }

    private static bool IsTerminalStep(string stepType)
    {
        return string.Equals(stepType, "Answer", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(stepType, "Summarize", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(stepType, "SynthesizeFindings", StringComparison.OrdinalIgnoreCase);
    }
}
