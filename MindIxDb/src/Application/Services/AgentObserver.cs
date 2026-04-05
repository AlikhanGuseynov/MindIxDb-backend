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
        if (string.Equals(observation.Outcome, "Success", StringComparison.OrdinalIgnoreCase))
        {
            if (observation.ConfidenceScore >= _options.MinConfidenceToFinish &&
                string.Equals(step.Type, "Answer", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new AgentObservationDecision("Finish", "Answer confidence reached", Finish: true));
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
}
