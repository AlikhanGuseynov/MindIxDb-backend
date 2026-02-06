using MindIxDb.Application.Orchestration;

public interface IAgentLoopController
{
    Task<AgentControllerDecision> DecideAsync(
        AgentExecutionState state,
        AgentLoopStepResult? lastResult,
        bool replanEnabled,
        bool askUserEnabled,
        bool llmAdvisoryEnabled,
        int maxIterations,
        int currentIteration,
        IAiProvider? advisoryProvider,
        CancellationToken ct);
}

public sealed class AgentLoopController : IAgentLoopController
{
    public async Task<AgentControllerDecision> DecideAsync(
        AgentExecutionState state,
        AgentLoopStepResult? lastResult,
        bool replanEnabled,
        bool askUserEnabled,
        bool llmAdvisoryEnabled,
        int maxIterations,
        int currentIteration,
        IAiProvider? advisoryProvider,
        CancellationToken ct)
    {
        var reasons = new List<string>();

        if (currentIteration >= maxIterations)
            return Build(ControllerDecisionType.Stop, lastResult?.StepId, new[] { "max_iterations_reached" });

        if (state.DoneCriteria.Where(c => c.Required).All(c => c.Status == DoneCriteriaStatus.Satisfied))
            return Build(ControllerDecisionType.Stop, lastResult?.StepId, new[] { "required_criteria_satisfied" });

        var impossible = state.DoneCriteria.Any(c => c.Required && c.Status == DoneCriteriaStatus.Blocked);
        if (impossible)
            return Build(ControllerDecisionType.Stop, lastResult?.StepId, new[] { "required_criteria_blocked" });

        if (lastResult?.QualityFlags.Contains("RAW_DATA_LEAK") == true)
        {
            reasons.Add("llm_safety_violation");
            if (replanEnabled)
            {
                var op = new ReplanOperation(PlanOpType.UpdateExpectedOutput, lastResult.StepId, lastResult.StepId, null, null,
                    "SAFETY", "Apply sanitization-only expected output");
                return Build(ControllerDecisionType.Replan, lastResult.StepId, reasons, new[] { op });
            }

            return Build(ControllerDecisionType.Stop, lastResult.StepId, reasons);
        }

        if (lastResult != null && lastResult.Status == AgentStepResultStatus.Failed)
        {
            var attempts = state.Steps.TryGetValue(lastResult.StepId, out var st) ? st.Attempt : 1;
            if (attempts >= 2)
            {
                reasons.Add("retry_budget_exhausted");
                if (replanEnabled)
                {
                    var op = new ReplanOperation(PlanOpType.SkipStep, lastResult.StepId, lastResult.StepId, null, null,
                        "FAILED_STEP", "Skip failed step after retry budget");
                    return Build(ControllerDecisionType.Replan, lastResult.StepId, reasons, new[] { op });
                }

                return Build(ControllerDecisionType.Stop, lastResult.StepId, reasons);
            }

            reasons.Add("retry_step");
            return Build(ControllerDecisionType.Continue, lastResult.StepId, reasons);
        }

        if (lastResult != null && lastResult.QualityFlags.Contains("ASK_USER_REQUIRED") && askUserEnabled)
        {
            var hasRequiredUserInputCriterion = state.DoneCriteria.Any(c => c.Type == DoneCriteriaType.UserInputRequired && c.Required);
            var mode = hasRequiredUserInputCriterion ? AskUserMode.Blocking : AskUserMode.NonBlocking;
            var payload = new AskUserPayload(Guid.NewGuid().ToString("N"), mode,
                "Нужны уточняющие данные от пользователя.", "missing_required_external_input", lastResult.StepId);
            return Build(ControllerDecisionType.AskUser, lastResult.StepId, new[] { "missing_user_input" }, askUserPayload: payload);
        }

        if (lastResult != null && lastResult.QualityFlags.Contains("AMBIGUOUS_RESULT") && replanEnabled)
        {
            var op = new ReplanOperation(PlanOpType.UpdateExpectedOutput, lastResult.StepId, lastResult.StepId, null, null,
                "AMBIGUOUS_RESULT", "Tighten expected output after ambiguous result");
            return Build(ControllerDecisionType.Replan, lastResult.StepId, new[] { "ambiguous_result_replan" }, new[] { op });
        }


        if (lastResult != null && lastResult.QualityFlags.Contains("LOW_CONFIDENCE"))
        {
            if (replanEnabled)
            {
                var op = new ReplanOperation(PlanOpType.UpdateExpectedOutput, lastResult.StepId, lastResult.StepId, null, null,
                    "LOW_CONFIDENCE", "Refine expected output due to low confidence");
                return Build(ControllerDecisionType.Replan, lastResult.StepId, new[] { "low_confidence_replan" }, new[] { op });
            }

            return Build(ControllerDecisionType.Continue, lastResult.StepId, new[] { "low_confidence_continue" });
        }

        if (!state.Steps.Values.Any(s => s.Status == AgentPlanStepStatus.Pending))
            return Build(ControllerDecisionType.Stop, lastResult?.StepId, new[] { "no_pending_steps" });

        if (llmAdvisoryEnabled && advisoryProvider != null)
        {
            var snapshot = new
            {
                state.Goal.NormalizedObjective,
                done = state.DoneCriteria.Select(x => new { x.CriteriaId, x.Status, x.Required }),
                last = lastResult == null ? null : new { lastResult.StepId, lastResult.StepType, lastResult.Status, lastResult.QualityFlags }
            };
            var prompt = "Return one token: CONTINUE|REPLAN|ASK_USER|STOP. Snapshot: " + System.Text.Json.JsonSerializer.Serialize(snapshot);
            var advisory = (await advisoryProvider.GenerateAnswerAsync(prompt, ct)).Trim().ToUpperInvariant();
            var mapped = advisory switch
            {
                "STOP" => ControllerDecisionType.Stop,
                "ASK_USER" when askUserEnabled => ControllerDecisionType.AskUser,
                "REPLAN" when replanEnabled => ControllerDecisionType.Replan,
                _ => ControllerDecisionType.Continue
            };

            return new AgentControllerDecision(Guid.NewGuid(), lastResult?.StepId, mapped,
                new[] { "llm_advisory" }, Array.Empty<ReplanOperation>(), null, DateTime.UtcNow, "LLM_ADVISORY");
        }

        return Build(ControllerDecisionType.Continue, lastResult?.StepId, new[] { "continue_execution" });
    }

    private static AgentControllerDecision Build(
        ControllerDecisionType decision,
        string? stepId,
        IReadOnlyList<string> reasons,
        IReadOnlyList<ReplanOperation>? ops = null,
        AskUserPayload? askUserPayload = null)
    {
        return new AgentControllerDecision(
            Guid.NewGuid(),
            stepId,
            decision,
            reasons,
            ops ?? Array.Empty<ReplanOperation>(),
            askUserPayload,
            DateTime.UtcNow,
            "HARD_RULE");
    }
}
