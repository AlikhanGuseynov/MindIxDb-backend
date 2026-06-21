using System.Text.Json;
using Microsoft.Extensions.Options;
using MindIxDb.Application.Orchestration;
using MindIxDb.Infrastructure.Observability;

public sealed class AgentOrchestrator : IAgentOrchestrator
{
    private readonly IEnumerable<IActionHandler> _handlers;
    private readonly IAgentPlanner _planner;
    private readonly ISqlGenerationTool _sqlGenerationTool;
    private readonly ISqlExecutionTool _sqlExecutionTool;
    private readonly IResultInterpreter _resultInterpreter;
    private readonly IAgentObserver _observer;
    private readonly IAnalyticalMemoryService _analyticalMemoryService;
    private readonly AgentTraceWriter _traceWriter;
    private readonly AgentRuntimeOptions _options;
    private readonly LangfuseTracing _tracing;

    public AgentOrchestrator(
        IEnumerable<IActionHandler> handlers,
        IAgentPlanner planner,
        ISqlGenerationTool sqlGenerationTool,
        ISqlExecutionTool sqlExecutionTool,
        IResultInterpreter resultInterpreter,
        IAgentObserver observer,
        IAnalyticalMemoryService analyticalMemoryService,
        AgentTraceWriter traceWriter,
        IOptions<AgentRuntimeOptions> options,
        LangfuseTracing tracing)
    {
        _handlers = handlers;
        _planner = planner;
        _sqlGenerationTool = sqlGenerationTool;
        _sqlExecutionTool = sqlExecutionTool;
        _resultInterpreter = resultInterpreter;
        _observer = observer;
        _analyticalMemoryService = analyticalMemoryService;
        _traceWriter = traceWriter;
        _options = options.Value;
        _tracing = tracing;
    }

    public async Task<AgentRunOutcome> RunAsync(AgentExecutionContext context, CancellationToken ct)
    {
        var modeOptions = _options.ResolveCurrentMode();
        context.Plan = await _planner.CreateInitialPlanAsync(context, ct);
        ApplyPlanToInvestigation(context);
        context.PlanHistory.Add(context.Plan);
        await _traceWriter.PersistPlanAsync(context, context.Plan, ct);

        PrimaryArtifactCandidate? primaryArtifactCandidate = null;
        var hasVisiblePrimaryArtifact = false;
        string? visiblePrimaryArtifactKind = null;
        var explicitChartRequest = IsExplicitChartRequest(context.UserInput);
        var explicitTableRequest = IsExplicitTableRequest(context.UserInput);
        var chartBuildFailed = false;
        string? chartFailureReason = null;

        while (context.RunState.IterationCount < modeOptions.MaxIterations)
        {
            var step = SelectNextStep(context);
            if (step is null)
            {
                context.FinalAnswer ??= await _resultInterpreter.BuildFinalAnswerAsync(
                    context,
                    BuildFinalAnswerPresentationContext(
                        hasVisiblePrimaryArtifact,
                        visiblePrimaryArtifactKind,
                        primaryArtifactCandidate,
                        explicitTableRequest,
                        explicitChartRequest,
                        chartBuildFailed,
                        chartFailureReason),
                    ct);
                hasVisiblePrimaryArtifact = await PromotePrimaryArtifactIfNeededAsync(
                    context,
                    primaryArtifactCandidate,
                    hasVisiblePrimaryArtifact,
                    ct);
                await PublishFinalAnswerAsync(context, "final", context.FinalAnswer, ct);
                await CommitAnalyticalMemoryAsync(context, ct);
                context.RunState.CompletionStatus = "Completed";
                context.RunState.StopReason = "NoMoreSteps";
                return new AgentRunOutcome(true, context.FinalAnswer);
            }

            context.RunState.IterationCount++;
            context.RunState.CurrentStepId = step.Id;
            step.AttemptCount++;
            step.Status = "Running";

            using var activity = _tracing.StartDiagnosticActivity("agent.step");
            activity?.SetTag("agent.iteration", context.RunState.IterationCount);
            activity?.SetTag("agent.step.id", step.Id);
            activity?.SetTag("agent.step.type", step.Type);

            var executionRoute = ResolveExecutionRoute(step.Type);
            activity?.SetTag("agent.step.route", executionRoute.ToString());

            if (executionRoute == AgentStepExecutionRoute.Final)
            {
                var answer = await _resultInterpreter.BuildFinalAnswerAsync(
                    context,
                    BuildFinalAnswerPresentationContext(
                        hasVisiblePrimaryArtifact,
                        visiblePrimaryArtifactKind,
                        primaryArtifactCandidate,
                        explicitTableRequest,
                        explicitChartRequest,
                        chartBuildFailed,
                        chartFailureReason),
                    ct);
                context.FinalAnswer = answer;
                step.Status = "Completed";

                var finalStepType = string.Equals(step.Type, "SynthesizeFindings", StringComparison.OrdinalIgnoreCase)
                    ? "SynthesizeFindings"
                    : "Answer";

                var answerStep = await _traceWriter.StartStepAsync(context, step, finalStepType, new
                {
                    step.Goal,
                    step.Type,
                    step.AttemptCount
                }, ct);
                await _traceWriter.CompleteStepAsync(context, answerStep, "Success", new
                {
                    text = answer,
                    outcome = "Success"
                }, null, ct);
                hasVisiblePrimaryArtifact = await PromotePrimaryArtifactIfNeededAsync(
                    context,
                    primaryArtifactCandidate,
                    hasVisiblePrimaryArtifact,
                    ct);
                await PublishFinalAnswerAsync(context, step.Id, answer, ct);

                var synthesisConfidence = EstimateFinalConfidence(context);
                context.Results[step.Id] = new AgentStepObservation
                {
                    StepId = step.Id,
                    Outcome = "Success",
                    Text = answer,
                    Findings = new List<string> { answer },
                    AnswerReady = true,
                    InformationGain = 1.0,
                    ConfidenceDelta = 0.0,
                    ContradictionRisk = context.Investigation.Contradictions.Count > 0 ? 0.4 : 0.0,
                    ConfidenceScore = synthesisConfidence
                };
                ApplyObservationToInvestigation(context, context.Results[step.Id]);

                context.RunState.CompletionStatus = "Completed";
                context.RunState.StopReason = "ConfidenceReached";
                context.RunState.ConfidenceScore = synthesisConfidence;
                await CommitAnalyticalMemoryAsync(context, ct);
                return new AgentRunOutcome(true, answer);
            }

            await _traceWriter.EmitStatusAsync(context, $"running:{step.Type}", $"step {step.Id} started", ct);

            try
            {
                if (executionRoute == AgentStepExecutionRoute.Chart)
                {
                    var persistedChartStep = await _traceWriter.StartStepAsync(context, step, "BuildChart", new
                    {
                        step.Title,
                        step.Goal,
                        args = step.Args,
                        attempt = step.AttemptCount
                    }, ct);

                    var chartResult = await BuildChartAsync(context, step, ct);
                    chartBuildFailed = false;
                    chartFailureReason = null;
                    var chartObservation = new AgentStepObservation
                    {
                        StepId = step.Id,
                        Outcome = "Success",
                        Text = chartResult.Text,
                        Data = chartResult.Data,
                        Findings = string.IsNullOrWhiteSpace(chartResult.Text)
                            ? new List<string> { "Chart artifact was built from available evidence." }
                            : new List<string> { chartResult.Text! },
                        Evidence = new List<string> { "Chart specification generated from a validated dataset." },
                        InformationGain = 0.35,
                        ConfidenceDelta = 0.1,
                        ContradictionRisk = 0.0,
                        ConfidenceScore = 1.0
                    };

                    context.Results[step.Id] = chartObservation;
                    ApplyObservationToInvestigation(context, chartObservation);
                    step.LastObservationId = chartObservation.ObservationId;

                    var chartPresentation = explicitChartRequest
                        ? MessagePartPresentation.VisibleArtifact(step.Id, "chart requested by user")
                        : MessagePartPresentation.CollapsedArtifact(step.Id, "supporting chart artifact");

                    var chartPart = await _traceWriter.AddChartPartAsync(
                        context,
                        step.Id,
                        $"Chart ({step.Id})",
                        chartResult.Data!,
                        chartPresentation,
                        ct);

                    if (explicitChartRequest)
                    {
                        hasVisiblePrimaryArtifact = true;
                        visiblePrimaryArtifactKind = "chart";
                    }
                    else
                    {
                        primaryArtifactCandidate = SelectPrimaryArtifactCandidate(
                            primaryArtifactCandidate,
                            new PrimaryArtifactCandidate(chartPart.Id, step.Id, "chart", 10, chartPart.Order));
                    }

                    if (!string.IsNullOrWhiteSpace(chartResult.Text))
                    {
                        var chartTextPresentation = explicitChartRequest
                            ? MessagePartPresentation.VisibleFinding(step.Id, "chart finding")
                            : MessagePartPresentation.CollapsedTrace(step.Id, "supporting chart observation");

                        await _traceWriter.AddTextPartAsync(
                            context,
                            step.Id,
                            chartResult.Text!,
                            chartTextPresentation,
                            ct);
                    }

                    await _traceWriter.CompleteStepAsync(context, persistedChartStep, "Success", new
                    {
                        result = chartResult
                    }, null, ct);

                    step.Status = "Completed";
                    continue;
                }

                if (executionRoute == AgentStepExecutionRoute.ReasoningOnly)
                {
                    var persistedReasoningStep = await _traceWriter.StartStepAsync(context, step, step.Type, new
                    {
                        step.Title,
                        step.Goal,
                        args = step.Args,
                        attempt = step.AttemptCount
                    }, ct);

                    var reasoningObservation = await _resultInterpreter.InterpretReasoningStepAsync(context, step, ct);
                    context.Results[step.Id] = reasoningObservation;
                    ApplyObservationToInvestigation(context, reasoningObservation);
                    step.LastObservationId = reasoningObservation.ObservationId;

                    await _traceWriter.CompleteStepAsync(context, persistedReasoningStep, "Success", new
                    {
                        observation = reasoningObservation
                    }, null, ct);

                    if (!string.IsNullOrWhiteSpace(reasoningObservation.Text))
                    {
                        await _traceWriter.AddTextPartAsync(
                            context,
                            step.Id,
                            reasoningObservation.Text,
                            MessagePartPresentation.CollapsedTrace(step.Id, "analytical reasoning observation"),
                            ct);
                    }

                    var reasoningDecision = await _observer.ObserveAsync(context, step, reasoningObservation, ct);
                    activity?.SetTag("agent.decision", reasoningDecision.Action);

                    var reasoningOutcome = await HandleDecisionAsync(
                            context,
                            step,
                            reasoningDecision,
                            primaryArtifactCandidate,
                            hasVisiblePrimaryArtifact,
                            visiblePrimaryArtifactKind,
                            explicitTableRequest,
                            explicitChartRequest,
                            chartBuildFailed,
                            chartFailureReason,
                            ct);
                    if (reasoningOutcome is not null)
                    {
                        return reasoningOutcome;
                    }

                    if (string.Equals(step.Status, "NeedsRefinement", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    step.Status = "Completed";
                    continue;
                }

                if (modeOptions.MaxSqlQueries > 0 && context.RunState.SqlQueryCount >= modeOptions.MaxSqlQueries)
                {
                    context.RunState.CompletionStatus = "Stopped";
                    context.RunState.StopReason = "SqlQueryBudget";
                    context.FinalAnswer = await _resultInterpreter.BuildFinalAnswerAsync(
                        context,
                        BuildFinalAnswerPresentationContext(
                            hasVisiblePrimaryArtifact,
                            visiblePrimaryArtifactKind,
                            primaryArtifactCandidate,
                            explicitTableRequest,
                            explicitChartRequest,
                            chartBuildFailed,
                            chartFailureReason),
                        ct);
                    await PublishFinalAnswerAsync(context, step.Id, context.FinalAnswer, ct);
                    return new AgentRunOutcome(false, context.FinalAnswer, context.RunState.StopReason);
                }

                var request = await _sqlGenerationTool.GenerateAsync(context, step, ct);
                context.RunState.SqlQueryCount++;
                var persistedStep = await _traceWriter.StartStepAsync(context, step, "ExecuteSql", new
                {
                    step.Title,
                    step.Goal,
                    request.Sql,
                    request.RowLimit,
                    request.Metadata,
                    attempt = step.AttemptCount
                }, ct);

                var executionResult = await _sqlExecutionTool.ExecuteAsync(context, step, request, ct);
                var observation = await _resultInterpreter.InterpretAsync(context, step, request, executionResult, ct);
                context.Results[step.Id] = observation;
                ApplyObservationToInvestigation(context, observation);
                step.LastObservationId = observation.ObservationId;

                await _traceWriter.CompleteStepAsync(context, persistedStep, "Success", new
                {
                    request.Sql,
                    observation,
                    data = JsonSerializer.Deserialize<object>(executionResult)
                }, null, ct);

                var decision = await _observer.ObserveAsync(context, step, observation, ct);
                activity?.SetTag("agent.decision", decision.Action);
                var resultRowCount = GetResultRowCount(executionResult);

                if (resultRowCount > 0 &&
                    AgentDatasetDescriptorExtractor.TryExtract(step.Id, executionResult, out var datasetDescriptor) &&
                    datasetDescriptor is not null)
                {
                    context.ResultDatasets[step.Id] = datasetDescriptor;
                }

                var resultPresentation = decision.Finish
                    ? MessagePartPresentation.VisibleArtifact(step.Id, "final supporting SQL result")
                    : MessagePartPresentation.CollapsedArtifact(step.Id, "intermediate SQL result");

                var tablePart = await _traceWriter.AddTablePartAsync(
                    context,
                    step.Id,
                    $"Result ({step.Id})",
                    executionResult,
                    resultPresentation,
                    ct);

                if (decision.Finish)
                {
                    hasVisiblePrimaryArtifact = true;
                    visiblePrimaryArtifactKind = "table";
                }
                else if (!decision.Retry && !decision.Replan && resultRowCount > 0)
                {
                    primaryArtifactCandidate = SelectPrimaryArtifactCandidate(
                        primaryArtifactCandidate,
                        new PrimaryArtifactCandidate(
                            tablePart.Id,
                            step.Id,
                            "table",
                            explicitTableRequest ? 30 : 20,
                            tablePart.Order));
                }

                if (!string.IsNullOrWhiteSpace(observation.Text) && !decision.Finish)
                {
                    await _traceWriter.AddTextPartAsync(
                        context,
                        step.Id,
                        observation.Text,
                        MessagePartPresentation.CollapsedTrace(step.Id, "intermediate observation"),
                        ct);
                }

                if (decision.Retry)
                {
                    context.RunState.RecoverableFailureCount++;
                    step.Status = "NeedsRefinement";
                    continue;
                }

                if (decision.Replan)
                {
                    context.RunState.RecoverableFailureCount++;
                    step.Status = "NeedsRefinement";
                    context.Plan = await _planner.RefinePlanAsync(context, decision.Detail ?? "Replan requested", ct);
                    ApplyPlanToInvestigation(context);
                    context.PlanHistory.Add(context.Plan);
                    await _traceWriter.PersistPlanAsync(context, context.Plan, ct);
                    continue;
                }

                if (decision.Finish)
                {
                    context.FinalAnswer = await _resultInterpreter.BuildFinalAnswerAsync(
                        context,
                        BuildFinalAnswerPresentationContext(
                            hasVisiblePrimaryArtifact,
                            visiblePrimaryArtifactKind,
                            primaryArtifactCandidate,
                            explicitTableRequest,
                            explicitChartRequest,
                            chartBuildFailed,
                            chartFailureReason),
                        ct);
                    await PublishFinalAnswerAsync(context, step.Id, context.FinalAnswer, ct);
                    context.RunState.CompletionStatus = "Completed";
                    context.RunState.StopReason = "ConfidenceReached";
                    context.RunState.ConfidenceScore = observation.ConfidenceScore;
                    await CommitAnalyticalMemoryAsync(context, ct);
                    return new AgentRunOutcome(true, context.FinalAnswer);
                }

                if (string.Equals(decision.Action, "Fail", StringComparison.OrdinalIgnoreCase))
                {
                    context.RunState.CompletionStatus = "Failed";
                    context.RunState.StopReason = "Unanswerable";
                    context.FinalAnswer = await _resultInterpreter.BuildFinalAnswerAsync(
                        context,
                        BuildFinalAnswerPresentationContext(
                            hasVisiblePrimaryArtifact,
                            visiblePrimaryArtifactKind,
                            primaryArtifactCandidate,
                            explicitTableRequest,
                            explicitChartRequest,
                            chartBuildFailed,
                            chartFailureReason),
                        ct);
                    await PublishFinalAnswerAsync(context, step.Id, context.FinalAnswer, ct);
                    return new AgentRunOutcome(false, context.FinalAnswer, decision.Detail);
                }

                step.Status = "Completed";
            }
            catch (Exception ex)
            {
                step.Status = "Failed";
                context.RunState.RecoverableFailureCount++;
                if (string.Equals(step.Type, "BuildChart", StringComparison.OrdinalIgnoreCase))
                {
                    chartBuildFailed = true;
                    chartFailureReason = ex.Message;
                }

                await _traceWriter.AddErrorPartAsync(
                    context,
                    step.Id,
                    ex.Message,
                    MessagePartPresentation.CollapsedError(step.Id, "recoverable step error"),
                    ct);

                var failedStepType = string.Equals(step.Type, "BuildChart", StringComparison.OrdinalIgnoreCase)
                    ? "BuildChart"
                    : IsReasoningOnlyStepType(step.Type)
                        ? step.Type
                        : "ExecuteSql";

                var failedStep = await _traceWriter.StartStepAsync(context, step, failedStepType, new
                {
                    step.Title,
                    step.Goal,
                    attempt = step.AttemptCount
                }, ct);
                await _traceWriter.CompleteStepAsync(context, failedStep, "Failed", null, ex.Message, ct);

                if (context.RunState.RecoverableFailureCount > modeOptions.MaxRecoverableFailures)
                {
                    context.RunState.CompletionStatus = "Failed";
                    context.RunState.StopReason = "FailureThreshold";

                    // Даже при превышении порога ошибок агент обязан довести цепочку до вывода:
                    // строим лучший возможный ответ из уже собранных данных, а не возвращаем пустоту.
                    context.FinalAnswer ??= await _resultInterpreter.BuildFinalAnswerAsync(
                        context,
                        BuildFinalAnswerPresentationContext(
                            hasVisiblePrimaryArtifact,
                            visiblePrimaryArtifactKind,
                            primaryArtifactCandidate,
                            explicitTableRequest,
                            explicitChartRequest,
                            chartBuildFailed,
                            chartFailureReason),
                        ct);
                    await PublishFinalAnswerAsync(context, "final", context.FinalAnswer, ct);
                    return new AgentRunOutcome(false, context.FinalAnswer, ex.Message);
                }

                context.Plan = await _planner.RefinePlanAsync(context, ex.Message, ct);
                ApplyPlanToInvestigation(context);
                context.PlanHistory.Add(context.Plan);
                await _traceWriter.PersistPlanAsync(context, context.Plan, ct);
            }
        }

        context.RunState.CompletionStatus = "Stopped";
        context.RunState.StopReason = "MaxIterations";
        hasVisiblePrimaryArtifact = await PromotePrimaryArtifactIfNeededAsync(context, primaryArtifactCandidate, hasVisiblePrimaryArtifact, ct);
        context.FinalAnswer ??= await _resultInterpreter.BuildFinalAnswerAsync(
            context,
            BuildFinalAnswerPresentationContext(
                hasVisiblePrimaryArtifact,
                visiblePrimaryArtifactKind,
                primaryArtifactCandidate,
                explicitTableRequest,
                explicitChartRequest,
                chartBuildFailed,
                chartFailureReason),
            ct);
        await PublishFinalAnswerAsync(context, "final", context.FinalAnswer, ct);
        return new AgentRunOutcome(false, context.FinalAnswer, context.RunState.StopReason);
    }

    private static AgentExecutionStep? SelectNextStep(AgentExecutionContext context)
    {
        return context.Plan?.Steps.FirstOrDefault(step =>
            !string.Equals(step.Status, "Completed", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(step.Status, "Skipped", StringComparison.OrdinalIgnoreCase) &&
            step.DependsOn.All(id => context.Results.ContainsKey(id)));
    }

    private async Task<AgentRunOutcome?> HandleDecisionAsync(
        AgentExecutionContext context,
        AgentExecutionStep step,
        AgentObservationDecision decision,
        PrimaryArtifactCandidate? primaryArtifactCandidate,
        bool hasVisiblePrimaryArtifact,
        string? visiblePrimaryArtifactKind,
        bool explicitTableRequest,
        bool explicitChartRequest,
        bool chartBuildFailed,
        string? chartFailureReason,
        CancellationToken ct)
    {
        if (decision.Retry)
        {
            context.RunState.RecoverableFailureCount++;
            step.Status = "NeedsRefinement";
            return null;
        }

        if (decision.Replan)
        {
            context.RunState.RecoverableFailureCount++;
            step.Status = "NeedsRefinement";
            context.Plan = await _planner.RefinePlanAsync(context, decision.Detail ?? "Replan requested", ct);
            ApplyPlanToInvestigation(context);
            context.PlanHistory.Add(context.Plan);
            await _traceWriter.PersistPlanAsync(context, context.Plan, ct);
            return null;
        }

        if (decision.Finish)
        {
            step.Status = "Completed";
            context.FinalAnswer = await _resultInterpreter.BuildFinalAnswerAsync(
                context,
                BuildFinalAnswerPresentationContext(
                    hasVisiblePrimaryArtifact,
                    visiblePrimaryArtifactKind,
                    primaryArtifactCandidate,
                    explicitTableRequest,
                    explicitChartRequest,
                    chartBuildFailed,
                    chartFailureReason),
                ct);
            await PublishFinalAnswerAsync(context, step.Id, context.FinalAnswer, ct);
            context.RunState.CompletionStatus = "Completed";
            context.RunState.StopReason = "ConfidenceReached";
            context.RunState.ConfidenceScore = context.Results.TryGetValue(step.Id, out var observation)
                ? observation.ConfidenceScore
                : null;
            await CommitAnalyticalMemoryAsync(context, ct);
            return new AgentRunOutcome(true, context.FinalAnswer);
        }

        if (string.Equals(decision.Action, "Fail", StringComparison.OrdinalIgnoreCase))
        {
            step.Status = "Failed";
            context.RunState.CompletionStatus = "Failed";
            context.RunState.StopReason = "Unanswerable";
            context.FinalAnswer = await _resultInterpreter.BuildFinalAnswerAsync(
                context,
                BuildFinalAnswerPresentationContext(
                    hasVisiblePrimaryArtifact,
                    visiblePrimaryArtifactKind,
                    primaryArtifactCandidate,
                    explicitTableRequest,
                    explicitChartRequest,
                    chartBuildFailed,
                    chartFailureReason),
                ct);
            await PublishFinalAnswerAsync(context, step.Id, context.FinalAnswer, ct);
            return new AgentRunOutcome(false, context.FinalAnswer, decision.Detail);
        }

        return null;
    }

    private static bool IsFinalStepType(string stepType)
    {
        return string.Equals(stepType, "Answer", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(stepType, "Summarize", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(stepType, "SynthesizeFindings", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsReasoningOnlyStepType(string stepType)
    {
        return string.Equals(stepType, "ClarifyOrAssume", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(stepType, "DefineMetric", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(stepType, "GenerateHypotheses", StringComparison.OrdinalIgnoreCase);
    }

    private static AgentStepExecutionRoute ResolveExecutionRoute(string stepType)
    {
        if (IsFinalStepType(stepType))
            return AgentStepExecutionRoute.Final;

        if (string.Equals(stepType, "BuildChart", StringComparison.OrdinalIgnoreCase))
            return AgentStepExecutionRoute.Chart;

        if (IsReasoningOnlyStepType(stepType))
            return AgentStepExecutionRoute.ReasoningOnly;

        return AgentStepExecutionRoute.SqlBacked;
    }

    private static double EstimateFinalConfidence(AgentExecutionContext context)
    {
        var observations = context.Results.Values.ToArray();
        if (observations.Length == 0)
            return 0.4;

        var averageObservationConfidence = observations
            .Select(observation => observation.ConfidenceScore)
            .Where(score => score.HasValue)
            .Select(score => score!.Value)
            .DefaultIfEmpty(0.55)
            .Average();

        var contradictionPenalty = context.Investigation.Contradictions.Count > 0 ? 0.15 : 0.0;
        var unknownPenalty = context.Investigation.RemainingUnknowns.Count > 0 ? 0.08 : 0.0;
        var evidenceBonus = context.Investigation.Evidence.Count > 0 ? 0.08 : 0.0;

        return Math.Clamp(
            Math.Round(averageObservationConfidence + evidenceBonus - contradictionPenalty - unknownPenalty, 2),
            0.1,
            0.95);
    }

    private static void ApplyPlanToInvestigation(AgentExecutionContext context)
    {
        if (context.Plan is null)
            return;

        context.Investigation.SetInvestigationGoal(context.Plan.InvestigationGoal);
        context.Investigation.SetBusinessQuestion(context.UserInput, context.Plan.BusinessQuestion);
        context.Investigation.AddMetricDefinition(context.Plan.MetricDefinition);
    }

    private static void ApplyObservationToInvestigation(
        AgentExecutionContext context,
        AgentStepObservation observation)
    {
        context.Investigation.AddHypothesis(observation.Hypothesis, observation.HypothesisStatus);
        context.Investigation.AddHypotheses(observation.Hypotheses, observation.HypothesisStatus);
        context.Investigation.AddEvidence(observation.Evidence, observation.StepId, observation.Hypothesis);
        context.Investigation.AddFindings(observation.Findings);
        context.Investigation.AddAssumptions(observation.Assumptions);
        context.Investigation.AddContradictions(observation.Contradictions);
        context.Investigation.AddRemainingUnknowns(observation.RemainingUnknowns);
        context.Investigation.AddNextBestAnalysis(observation.NextBestAction);

        if (observation.AnswerReady)
            context.Investigation.AddDecisionRecommendation(observation.Text);
    }

    private async Task<bool> PromotePrimaryArtifactIfNeededAsync(
        AgentExecutionContext context,
        PrimaryArtifactCandidate? candidate,
        bool hasVisiblePrimaryArtifact,
        CancellationToken ct)
    {
        if (hasVisiblePrimaryArtifact || candidate is null)
            return hasVisiblePrimaryArtifact;

        await _traceWriter.PromotePartPresentationAsync(
            context.ChatId,
            candidate.PartId,
            MessagePartPresentation.VisibleArtifact(candidate.StepId, "primary supporting result"),
            ct);

        return true;
    }

    private static PrimaryArtifactCandidate SelectPrimaryArtifactCandidate(
        PrimaryArtifactCandidate? current,
        PrimaryArtifactCandidate next)
    {
        if (current is null)
            return next;

        if (next.Priority > current.Priority)
            return next;

        return next.Priority == current.Priority && next.Order >= current.Order
            ? next
            : current;
    }

    private static FinalAnswerPresentationContext BuildFinalAnswerPresentationContext(
        bool hasVisiblePrimaryArtifact,
        string? visiblePrimaryArtifactKind,
        PrimaryArtifactCandidate? candidate,
        bool userAskedForTable,
        bool userAskedForChart,
        bool chartBuildFailed,
        string? chartFailureReason)
    {
        var hasVisibleFallbackArtifact = hasVisiblePrimaryArtifact || candidate is not null;

        return new FinalAnswerPresentationContext(
            hasVisibleFallbackArtifact,
            visiblePrimaryArtifactKind ?? candidate?.Kind,
            userAskedForTable,
            userAskedForChart,
            chartBuildFailed,
            hasVisibleFallbackArtifact,
            chartFailureReason);
    }

    private static int GetResultRowCount(string executionResult)
    {
        try
        {
            using var doc = JsonDocument.Parse(executionResult);
            var root = doc.RootElement;

            if (root.TryGetProperty("rowCount", out var rowCountEl) && rowCountEl.ValueKind == JsonValueKind.Number)
                return rowCountEl.GetInt32();

            return root.TryGetProperty("rows", out var rowsEl) && rowsEl.ValueKind == JsonValueKind.Array
                ? rowsEl.GetArrayLength()
                : 0;
        }
        catch
        {
            return 0;
        }
    }

    private Task PublishFinalAnswerAsync(
        AgentExecutionContext context,
        string stepId,
        string answer,
        CancellationToken ct)
    {
        return _traceWriter.AddTextPartAsync(
            context,
            stepId,
            answer,
            MessagePartPresentation.Final(stepId, "final answer"),
            ct);
    }

    private async Task CommitAnalyticalMemoryAsync(AgentExecutionContext context, CancellationToken ct)
    {
        await _analyticalMemoryService.CommitValidatedMemoryAsync(context, ct);
    }

    private static bool IsExplicitChartRequest(string userInput)
    {
        if (string.IsNullOrWhiteSpace(userInput))
            return false;

        var normalized = userInput.ToLowerInvariant();
        return normalized.Contains("chart") ||
               normalized.Contains("graph") ||
               normalized.Contains("plot") ||
               normalized.Contains("visual") ||
               normalized.Contains("\u0433\u0440\u0430\u0444\u0438\u043a") ||
               normalized.Contains("\u0434\u0438\u0430\u0433\u0440\u0430\u043c") ||
               normalized.Contains("\u0432\u0438\u0437\u0443\u0430\u043b");
    }

    private static bool IsExplicitTableRequest(string userInput)
    {
        if (string.IsNullOrWhiteSpace(userInput))
            return false;

        var normalized = userInput.ToLowerInvariant();
        return normalized.Contains("table") ||
               normalized.Contains("tabular") ||
               normalized.Contains("\u0442\u0430\u0431\u043b\u0438\u0446");
    }

    private sealed record PrimaryArtifactCandidate(
        Guid PartId,
        string StepId,
        string Kind,
        int Priority,
        int Order);

    private enum AgentStepExecutionRoute
    {
        ReasoningOnly,
        SqlBacked,
        Chart,
        Final
    }

    private async Task<StepResult> BuildChartAsync(AgentExecutionContext context, AgentExecutionStep step, CancellationToken ct)
    {
        var chartHandler = _handlers.FirstOrDefault(x => string.Equals(x.Type, "BuildChart", StringComparison.OrdinalIgnoreCase))
                           ?? throw new InvalidOperationException("No handler for type BuildChart");

        var args = step.Args ?? throw new InvalidOperationException($"BuildChart step '{step.Id}' is missing args.");
        ValidateChartArgs(context, step, args);
        var orchestrationContext = new OrchestrationContext
        {
            ProjectId = context.ProjectId,
            DatabaseId = context.DatabaseId,
            UserId = context.UserId,
            DefaultRowLimit = context.DefaultRowLimit
        };

        foreach (var result in context.Results)
        {
            orchestrationContext.Results[result.Key] = new StepResult(
                result.Value.StepId,
                Type: "ExecuteSql",
                Text: result.Value.Text,
                Data: result.Value.Data);
        }

        var legacyStep = new Step(
            step.Id,
            "BuildChart",
            args,
            Title: step.Title,
            Description: step.Goal);

        return await chartHandler.HandleAsync(legacyStep, orchestrationContext, ct);
    }

    private static void ValidateChartArgs(AgentExecutionContext context, AgentExecutionStep step, JsonElement args)
    {
        if (!args.TryGetProperty("sourceStepId", out var sourceStepElement))
            throw new InvalidOperationException($"BuildChart step '{step.Id}' is missing sourceStepId.");

        var sourceStepId = sourceStepElement.GetString();
        if (string.IsNullOrWhiteSpace(sourceStepId))
            throw new InvalidOperationException($"BuildChart step '{step.Id}' has an empty sourceStepId.");

        if (!context.ResultDatasets.TryGetValue(sourceStepId, out var dataset))
            throw new InvalidOperationException(
                $"Chart source step '{sourceStepId}' does not expose reusable dataset metadata for BuildChart.");

        if (!args.TryGetProperty("encoding", out var encodingElement))
            throw new InvalidOperationException(
                $"BuildChart step '{step.Id}' is missing encoding. Available columns for '{sourceStepId}': {FormatColumnList(dataset.Columns)}.");

        var columnSet = new HashSet<string>(dataset.Columns.Select(column => column.Name), StringComparer.OrdinalIgnoreCase);
        var invalidFields = new List<string>();

        if (!encodingElement.TryGetProperty("x", out var xElement) || string.IsNullOrWhiteSpace(xElement.GetString()))
        {
            invalidFields.Add("x=<missing>");
        }
        else
        {
            var x = xElement.GetString()!;
            if (!columnSet.Contains(x))
                invalidFields.Add($"x={x}");
        }

        if (!encodingElement.TryGetProperty("y", out var yElement) || yElement.ValueKind != JsonValueKind.Array)
        {
            invalidFields.Add("y=<missing>");
        }
        else
        {
            var yColumns = yElement
                .EnumerateArray()
                .Select(element => element.GetString())
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value!)
                .ToArray();

            if (yColumns.Length == 0)
            {
                invalidFields.Add("y=<missing>");
            }
            else
            {
                foreach (var yColumn in yColumns)
                {
                    if (!columnSet.Contains(yColumn))
                        invalidFields.Add($"y={yColumn}");
                }
            }
        }

        if (encodingElement.TryGetProperty("series", out var seriesElement))
        {
            var series = seriesElement.GetString();
            if (!string.IsNullOrWhiteSpace(series) && !columnSet.Contains(series))
                invalidFields.Add($"series={series}");
        }

        if (invalidFields.Count == 0)
            return;

        throw new InvalidOperationException(
            $"Invalid chart encoding for source step '{sourceStepId}'. Available columns: {FormatColumnList(dataset.Columns)}. Invalid fields: {string.Join(", ", invalidFields)}.");
    }

    private static string FormatColumnList(IEnumerable<AgentDatasetColumnDescriptor> columns)
    {
        return string.Join(", ", columns.Select(column =>
            string.IsNullOrWhiteSpace(column.Type)
                ? column.Name
                : $"{column.Name} ({column.Type})"));
    }
}
