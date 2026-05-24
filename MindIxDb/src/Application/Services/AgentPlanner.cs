using System.Text.Json;
using MindIxDb.Application.Orchestration;

public sealed class AgentPlanner : IAgentPlanner
{
    private readonly IAiProviderFactory _aiFactory;
    private readonly IChatSummaryService _chatSummaryService;
    private readonly IPromptBuilder _promptBuilder;

    public AgentPlanner(
        IAiProviderFactory aiFactory,
        IChatSummaryService chatSummaryService,
        IPromptBuilder promptBuilder)
    {
        _aiFactory = aiFactory;
        _chatSummaryService = chatSummaryService;
        _promptBuilder = promptBuilder;
    }

    public async Task<AgentExecutionPlan> CreateInitialPlanAsync(AgentExecutionContext context, CancellationToken ct)
    {
        var ai = _aiFactory.GetProvider(AiModel.Gpt41Mini);
        var intro = _promptBuilder.BuildIntro();
        var schema = await _promptBuilder.BuildSchemaDescription(context.ProjectId, context.DatabaseId, context.UserId);
        var chatSummary = await _chatSummaryService.GetSummaryAsync(context.ChatId, ct);
        var prompt = _promptBuilder.BuildAgentPlanPrompt(
            context.UserInput,
            intro,
            schema,
            "Read-only workflow. Use safe, project-scoped analysis steps only.",
            chatSummary,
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
                         context.ResultDatasets.Values.ToArray(),
                         reason)
                     + $"\nPRIOR PLAN JSON:\n{priorPlanJson}";

        var raw = await ai.GenerateAnswerAsync(prompt, ct);
        return ParsePlan(raw, (context.Plan?.Revision ?? 1) + 1);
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

                    steps.Add(new AgentExecutionStep
                    {
                        Id = id,
                        Title = title,
                        Type = stepType,
                        Goal = goal,
                        DependsOn = dependsOn,
                        Args = args,
                        ToolKind = MapToolKind(stepType)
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
                    ToolKind = "DirectAnswer"
                });
            }

            return new AgentExecutionPlan
            {
                Revision = revision,
                Summary = string.IsNullOrWhiteSpace(summary) ? "Agent query plan" : summary,
                Version = version,
                InvestigationGoal = investigationGoal,
                BusinessQuestion = businessQuestion,
                MetricDefinition = metricDefinition,
                Steps = steps,
                Status = "Planned"
            };
        }
        catch
        {
            return BuildFallbackPlan(revision);
        }
    }

    private static AgentExecutionPlan BuildFallbackPlan(int revision)
    {
        return new AgentExecutionPlan
        {
            Revision = revision,
            Summary = "Fallback plan",
            InvestigationGoal = "Answer the user's data question with grounded evidence.",
            BusinessQuestion = "User data question",
            Steps = new List<AgentExecutionStep>
            {
                new()
                {
                    Id = "s1",
                    Title = "Define analysis assumptions",
                    Type = "ClarifyOrAssume",
                    Goal = "Frame the question and record safe assumptions before querying",
                    ToolKind = "Reasoning"
                },
                new()
                {
                    Id = "s2",
                    Title = "Retrieve relevant project evidence",
                    Type = "TestHypothesis",
                    Goal = "Find the most relevant project evidence for the user's question",
                    DependsOn = new List<string> { "s1" },
                    ToolKind = "SqlExecution"
                },
                new()
                {
                    Id = "s3",
                    Title = "Answer the user",
                    Type = "Answer",
                    Goal = "Provide the final grounded answer for the user",
                    DependsOn = new List<string> { "s2" },
                    ToolKind = "DirectAnswer"
                }
            }
        };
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

    private static bool IsTerminalStep(string stepType)
    {
        return string.Equals(stepType, "Answer", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(stepType, "Summarize", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(stepType, "SynthesizeFindings", StringComparison.OrdinalIgnoreCase);
    }
}
