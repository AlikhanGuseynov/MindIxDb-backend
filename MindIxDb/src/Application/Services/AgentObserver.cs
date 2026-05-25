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
        if (observation.NeedsClarification)
        {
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
                                  confidenceScore < _options.MinConfidenceToFinish;

        if (contradictionRisk >= 0.7)
        {
            return Task.FromResult(new AgentObservationDecision(
                "Replan",
                observation.NextBestAction ?? "Resolve contradictions before answering",
                Replan: true));
        }

        if (observation.AnswerReady && IsEvidenceSufficientToFinish(observation, confidenceScore, contradictionRisk))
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
                observation.NextBestAction ?? "Reduce remaining unknowns before final synthesis",
                Replan: true));
        }

        if (string.Equals(observation.Outcome, "Success", StringComparison.OrdinalIgnoreCase))
        {
            if (observation.ConfidenceScore.GetValueOrDefault() >= _options.MinConfidenceToFinish &&
                IsTerminalStep(step.Type) &&
                contradictionRisk < 0.4)
            {
                return Task.FromResult(new AgentObservationDecision("Finish", "Answer confidence reached", Finish: true));
            }

            if (informationGain <= 0.05 &&
                !string.IsNullOrWhiteSpace(observation.NextBestAction) &&
                step.AttemptCount >= 2)
            {
                return Task.FromResult(new AgentObservationDecision(
                    "Replan",
                    observation.NextBestAction,
                    Replan: true));
            }

            if (informationGain <= 0.1 && confidenceDelta <= 0 && hasBlockingUnknowns)
            {
                return Task.FromResult(new AgentObservationDecision(
                    "Replan",
                    observation.NextBestAction ?? "Choose a higher-value check for the remaining unknowns",
                    Replan: true));
            }

            return Task.FromResult(new AgentObservationDecision("Continue", "Proceed to the next step"));
        }

        if (context.RunState.RecoverableFailureCount >= _options.MaxRecoverableFailures)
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

    private bool IsEvidenceSufficientToFinish(
        AgentStepObservation observation,
        double confidenceScore,
        double contradictionRisk)
    {
        if (contradictionRisk >= 0.4)
            return false;

        if (confidenceScore < _options.MinConfidenceToFinish)
            return false;

        return observation.Evidence.Count > 0 ||
               observation.Findings.Count > 0 ||
               !string.IsNullOrWhiteSpace(observation.Text);
    }

    private static bool IsTerminalStep(string stepType)
    {
        return string.Equals(stepType, "Answer", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(stepType, "Summarize", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(stepType, "SynthesizeFindings", StringComparison.OrdinalIgnoreCase);
    }
}
