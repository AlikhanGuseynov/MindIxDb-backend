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
                "Finish",
                observation.ClarificationQuestion ?? "Clarification is required before a reliable answer can be produced",
                Finish: true));
        }

        if (observation.ContradictionRisk.GetValueOrDefault() >= 0.7 ||
            observation.Contradictions.Count > 0 &&
            observation.ConfidenceScore.GetValueOrDefault() < _options.MinConfidenceToFinish)
        {
            return Task.FromResult(new AgentObservationDecision(
                "Replan",
                observation.NextBestAction ?? "Resolve contradictions before answering",
                Replan: true));
        }

        if (observation.AnswerReady)
        {
            return Task.FromResult(new AgentObservationDecision(
                "Finish",
                "Observation indicates the answer is sufficiently grounded",
                Finish: true));
        }

        if (string.Equals(observation.Outcome, "Success", StringComparison.OrdinalIgnoreCase))
        {
            if (observation.ConfidenceScore.GetValueOrDefault() >= _options.MinConfidenceToFinish &&
                IsTerminalStep(step.Type))
            {
                return Task.FromResult(new AgentObservationDecision("Finish", "Answer confidence reached", Finish: true));
            }

            if (observation.InformationGain.GetValueOrDefault() <= 0.05 &&
                !string.IsNullOrWhiteSpace(observation.NextBestAction) &&
                step.AttemptCount >= 2)
            {
                return Task.FromResult(new AgentObservationDecision(
                    "Replan",
                    observation.NextBestAction,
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

    private static bool IsTerminalStep(string stepType)
    {
        return string.Equals(stepType, "Answer", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(stepType, "Summarize", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(stepType, "SynthesizeFindings", StringComparison.OrdinalIgnoreCase);
    }
}
