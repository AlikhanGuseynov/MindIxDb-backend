using Microsoft.Extensions.Options;
using MindIxDb.Application.Orchestration;

public sealed class AgentObserver : IAgentObserver
{
    private readonly AgentRuntimeOptions _options;

    public AgentObserver(IOptions<AgentRuntimeOptions> options)
    {
        _options = options.Value;
    }

    public Task<AgentObservationDecision> ObserveAsync(
        AgentExecutionContext context,
        AgentExecutionStep step,
        AgentStepObservation observation,
        CancellationToken ct)
    {
        var modeOptions = _options.ResolveCurrentMode();
        if (observation.NeedsClarification)
        {
            if (!modeOptions.AllowUserClarification)
            {
                return Task.FromResult(new AgentObservationDecision(
                    "Replan",
                    "Current investigation mode does not allow user clarification; proceed with safe assumptions or no-answer.",
                    Replan: true));
            }

            return Task.FromResult(new AgentObservationDecision(
                "Clarify",
                observation.ClarificationQuestion ?? "Clarification is required before a reliable answer can be produced",
                Finish: true));
        }

        var informationGain = observation.InformationGain.GetValueOrDefault();
        var confidenceDelta = observation.ConfidenceDelta.GetValueOrDefault();
        var contradictionRisk = ResolveContradictionRisk(observation);
        var confidenceScore = observation.ConfidenceScore.GetValueOrDefault();
        var hasBlockingUnknowns = observation.RemainingUnknowns.Count > 0 &&
                                  confidenceScore < modeOptions.MinConfidenceToFinish;
        var strictValidationEnabled = _options.EnableStrictValidationGates;
        var hasOpenContradiction = strictValidationEnabled && HasOpenHighImpactContradiction(context, observation);
        var missingRequiredValidation = strictValidationEnabled &&
                                        modeOptions.RequireValidationForHighConfidence &&
                                        confidenceScore >= modeOptions.MinConfidenceToFinish &&
                                        !HasValidationEvidence(context);

        if (strictValidationEnabled && (contradictionRisk >= 0.7 || hasOpenContradiction))
        {
            return Task.FromResult(new AgentObservationDecision(
                "Replan",
                ResolveNextBestAction(context, observation) ?? "Resolve contradictions before answering",
                Replan: true));
        }

        if (observation.AnswerReady &&
            !missingRequiredValidation &&
            !hasOpenContradiction &&
            IsEvidenceSufficientToFinish(observation, confidenceScore, contradictionRisk, modeOptions))
        {
            return Task.FromResult(new AgentObservationDecision(
                "Finish",
                "Observation indicates the answer is sufficiently grounded",
                Finish: true));
        }

        if (observation.AnswerReady && hasBlockingUnknowns)
        {
            return Task.FromResult(new AgentObservationDecision(
                "Replan",
                ResolveNextBestAction(context, observation) ?? "Reduce remaining unknowns before final synthesis",
                Replan: true));
        }

        if (string.Equals(observation.Outcome, "Success", StringComparison.OrdinalIgnoreCase))
        {
            if (observation.ConfidenceScore.GetValueOrDefault() >= modeOptions.MinConfidenceToFinish &&
                IsTerminalStep(step.Type) &&
                contradictionRisk < 0.4 &&
                !hasOpenContradiction &&
                !missingRequiredValidation)
            {
                return Task.FromResult(new AgentObservationDecision("Finish", "Answer confidence reached", Finish: true));
            }

            if (informationGain <= 0.05 &&
                !string.IsNullOrWhiteSpace(observation.NextBestAction) &&
                step.AttemptCount >= 2)
            {
                return Task.FromResult(new AgentObservationDecision(
                    "Replan",
                    ResolveNextBestAction(context, observation),
                    Replan: true));
            }

            if (informationGain <= 0.1 && confidenceDelta <= 0 && hasBlockingUnknowns)
            {
                return Task.FromResult(new AgentObservationDecision(
                    "Replan",
                    ResolveNextBestAction(context, observation) ?? "Choose a higher-value check for the remaining unknowns",
                    Replan: true));
            }

            return Task.FromResult(new AgentObservationDecision("Continue", "Proceed to the next step"));
        }

        if (context.RunState.RecoverableFailureCount >= modeOptions.MaxRecoverableFailures)
            return Task.FromResult(new AgentObservationDecision("Fail", "Failure threshold reached"));

        if (observation.ReplanRecommended || step.AttemptCount >= 2)
            return Task.FromResult(new AgentObservationDecision("Replan", "Replan based on the latest observation", Replan: true));

        if (observation.RetryRecommended)
            return Task.FromResult(new AgentObservationDecision("Retry", "Retry the current step", Retry: true));

        return Task.FromResult(new AgentObservationDecision("Fail", "Observation is terminal"));
    }

    private static double ResolveContradictionRisk(AgentStepObservation observation)
    {
        if (observation.Contradictions.Count > 0)
            return Math.Max(observation.ContradictionRisk.GetValueOrDefault(), 0.75);

        return observation.ContradictionRisk.GetValueOrDefault();
    }

    private static bool HasOpenHighImpactContradiction(
        AgentExecutionContext context,
        AgentStepObservation observation)
    {
        if (observation.Contradictions.Count > 0)
            return true;

        return context.Investigation.Contradictions.Any(contradiction =>
            !string.Equals(contradiction.Status, "Resolved", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(contradiction.Status, "Dismissed", StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(contradiction.Severity, "High", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(contradiction.Severity, "Medium", StringComparison.OrdinalIgnoreCase)));
    }

    private bool IsEvidenceSufficientToFinish(
        AgentStepObservation observation,
        double confidenceScore,
        double contradictionRisk,
        AgentRuntimeModeOptions modeOptions)
    {
        if (contradictionRisk >= 0.4)
            return false;

        if (confidenceScore < modeOptions.MinConfidenceToFinish)
            return false;

        return observation.Evidence.Count > 0 ||
               observation.Findings.Count > 0 ||
               !string.IsNullOrWhiteSpace(observation.Text);
    }

    private static bool HasValidationEvidence(AgentExecutionContext context)
    {
        return context.Plan?.Steps.Any(step =>
                   string.Equals(step.Type, "ValidateFinding", StringComparison.OrdinalIgnoreCase) &&
                   context.Results.ContainsKey(step.Id)) == true;
    }

    private static string? ResolveNextBestAction(AgentExecutionContext context, AgentStepObservation observation)
    {
        var ranked = context.Investigation.NextBestAnalyses
            .Select(candidate => new
            {
                Candidate = candidate,
                Score = ScoreNextBestAnalysis(candidate)
            })
            .OrderByDescending(item => item.Score)
            .FirstOrDefault();

        if (ranked is not null && !string.IsNullOrWhiteSpace(ranked.Candidate.Description))
            return ranked.Candidate.Description;

        return observation.NextBestAction;
    }

    private static double ScoreNextBestAnalysis(NextBestAnalysis candidate)
    {
        var dependencyMultiplier = candidate.DependencyReady ? 1.0 : 0.4;
        var score =
            candidate.ExpectedInformationGain * 0.35 +
            candidate.ExpectedUncertaintyReduction * 0.25 +
            candidate.BusinessImpact * 0.25 -
            candidate.EstimatedCost * 0.15;

        return Math.Round(Math.Clamp(score * dependencyMultiplier, 0.0, 1.0), 3);
    }

    private static bool IsTerminalStep(string stepType)
    {
        return string.Equals(stepType, "Answer", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(stepType, "Summarize", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(stepType, "SynthesizeFindings", StringComparison.OrdinalIgnoreCase);
    }
}
