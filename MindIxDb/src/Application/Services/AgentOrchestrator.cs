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
        _traceWriter = traceWriter;
        _options = options.Value;
        _tracing = tracing;
    }

    public async Task<AgentRunOutcome> RunAsync(AgentExecutionContext context, CancellationToken ct)
    {
        context.Plan = await _planner.CreateInitialPlanAsync(context, ct);
        context.PlanHistory.Add(context.Plan);
        await _traceWriter.PersistPlanAsync(context, context.Plan, ct);

        while (context.RunState.IterationCount < _options.MaxIterations)
        {
            var step = SelectNextStep(context);
            if (step is null)
            {
                context.FinalAnswer ??= await _resultInterpreter.BuildFinalAnswerAsync(context, ct);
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

            if (string.Equals(step.Type, "Answer", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(step.Type, "Summarize", StringComparison.OrdinalIgnoreCase))
            {
                var answer = await _resultInterpreter.BuildFinalAnswerAsync(context, ct);
                context.FinalAnswer = answer;
                step.Status = "Completed";

                var answerStep = await _traceWriter.StartStepAsync(context, step, "Answer", new
                {
                    step.Goal,
                    step.Type,
                    step.AttemptCount
                }, ct);
                await _traceWriter.AddTextPartAsync(context, step.Id, answer, ct);
                await _traceWriter.CompleteStepAsync(context, answerStep, "Success", new
                {
                    text = answer,
                    outcome = "Success"
                }, null, ct);

                context.Results[step.Id] = new AgentStepObservation
                {
                    StepId = step.Id,
                    Outcome = "Success",
                    Text = answer,
                    ConfidenceScore = 1.0
                };

                context.RunState.CompletionStatus = "Completed";
                context.RunState.StopReason = "ConfidenceReached";
                context.RunState.ConfidenceScore = 1.0;
                return new AgentRunOutcome(true, answer);
            }

            await _traceWriter.EmitStatusAsync(context, $"running:{step.Type}", $"step {step.Id} started", ct);

            try
            {
                if (string.Equals(step.Type, "BuildChart", StringComparison.OrdinalIgnoreCase))
                {
                    var persistedChartStep = await _traceWriter.StartStepAsync(context, step, "BuildChart", new
                    {
                        step.Title,
                        step.Goal,
                        args = step.Args,
                        attempt = step.AttemptCount
                    }, ct);

                    var chartResult = await BuildChartAsync(context, step, ct);
                    var chartObservation = new AgentStepObservation
                    {
                        StepId = step.Id,
                        Outcome = "Success",
                        Text = chartResult.Text,
                        Data = chartResult.Data,
                        ConfidenceScore = 1.0
                    };

                    context.Results[step.Id] = chartObservation;
                    step.LastObservationId = chartObservation.ObservationId;

                    await _traceWriter.AddChartPartAsync(context, step.Id, $"Chart ({step.Id})", chartResult.Data!, ct);
                    if (!string.IsNullOrWhiteSpace(chartResult.Text))
                        await _traceWriter.AddTextPartAsync(context, step.Id, chartResult.Text!, ct);

                    await _traceWriter.CompleteStepAsync(context, persistedChartStep, "Success", new
                    {
                        result = chartResult
                    }, null, ct);

                    step.Status = "Completed";
                    continue;
                }

                var request = await _sqlGenerationTool.GenerateAsync(context, step, ct);
                var persistedStep = await _traceWriter.StartStepAsync(context, step, "ExecuteSql", new
                {
                    step.Title,
                    step.Goal,
                    request.Sql,
                    request.RowLimit,
                    attempt = step.AttemptCount
                }, ct);

                var executionResult = await _sqlExecutionTool.ExecuteAsync(context, step, request, ct);
                var observation = await _resultInterpreter.InterpretAsync(context, step, request, executionResult, ct);
                context.Results[step.Id] = observation;
                step.LastObservationId = observation.ObservationId;

                await _traceWriter.AddTablePartAsync(context, step.Id, $"Result ({step.Id})", executionResult, ct);
                if (!string.IsNullOrWhiteSpace(observation.Text))
                    await _traceWriter.AddTextPartAsync(context, step.Id, observation.Text, ct);

                await _traceWriter.CompleteStepAsync(context, persistedStep, "Success", new
                {
                    request.Sql,
                    observation,
                    data = JsonSerializer.Deserialize<object>(executionResult)
                }, null, ct);

                var decision = await _observer.ObserveAsync(context, step, observation, ct);
                activity?.SetTag("agent.decision", decision.Action);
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
                    context.PlanHistory.Add(context.Plan);
                    await _traceWriter.PersistPlanAsync(context, context.Plan, ct);
                    continue;
                }

                if (decision.Finish)
                {
                    context.FinalAnswer = observation.Text ?? await _resultInterpreter.BuildFinalAnswerAsync(context, ct);
                    context.RunState.CompletionStatus = "Completed";
                    context.RunState.StopReason = "ConfidenceReached";
                    context.RunState.ConfidenceScore = observation.ConfidenceScore;
                    return new AgentRunOutcome(true, context.FinalAnswer);
                }

                step.Status = "Completed";
            }
            catch (Exception ex)
            {
                step.Status = "Failed";
                context.RunState.RecoverableFailureCount++;
                await _traceWriter.AddErrorPartAsync(context, step.Id, ex.Message, ct);

                var failedStep = await _traceWriter.StartStepAsync(context, step, "ExecuteSql", new
                {
                    step.Title,
                    step.Goal,
                    attempt = step.AttemptCount
                }, ct);
                await _traceWriter.CompleteStepAsync(context, failedStep, "Failed", null, ex.Message, ct);

                if (context.RunState.RecoverableFailureCount > _options.MaxRecoverableFailures)
                {
                    context.RunState.CompletionStatus = "Failed";
                    context.RunState.StopReason = "FailureThreshold";
                    return new AgentRunOutcome(false, null, ex.Message);
                }

                context.Plan = await _planner.RefinePlanAsync(context, ex.Message, ct);
                context.PlanHistory.Add(context.Plan);
                await _traceWriter.PersistPlanAsync(context, context.Plan, ct);
            }
        }

        context.RunState.CompletionStatus = "Stopped";
        context.RunState.StopReason = "MaxIterations";
        context.FinalAnswer ??= "A reliable answer could not be produced within the configured agent limits.";
        return new AgentRunOutcome(false, context.FinalAnswer, context.RunState.StopReason);
    }

    private static AgentExecutionStep? SelectNextStep(AgentExecutionContext context)
    {
        return context.Plan?.Steps.FirstOrDefault(step =>
            !string.Equals(step.Status, "Completed", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(step.Status, "Skipped", StringComparison.OrdinalIgnoreCase) &&
            step.DependsOn.All(id => context.Results.ContainsKey(id)));
    }

    private async Task<StepResult> BuildChartAsync(AgentExecutionContext context, AgentExecutionStep step, CancellationToken ct)
    {
        var chartHandler = _handlers.FirstOrDefault(x => string.Equals(x.Type, "BuildChart", StringComparison.OrdinalIgnoreCase))
                           ?? throw new InvalidOperationException("No handler for type BuildChart");

        var args = step.Args ?? throw new InvalidOperationException($"BuildChart step '{step.Id}' is missing args.");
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
}
