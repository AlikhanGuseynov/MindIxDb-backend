using MindIxDb.Application.Orchestration;

public interface IAgentFinalCheckService
{
    AgentFinalCheckResult Evaluate(AgentExecutionState state);
}

public sealed class AgentFinalCheckService : IAgentFinalCheckService
{
    public AgentFinalCheckResult Evaluate(AgentExecutionState state)
    {
        var criteria = state.DoneCriteria
            .Select(c => c with { EvaluatedAtUtc = DateTime.UtcNow })
            .ToList();

        var required = criteria.Where(c => c.Required).ToList();
        var missing = required.Where(c => c.Status != DoneCriteriaStatus.Satisfied).Select(c => c.CriteriaId).ToList();
        var blocked = required.Where(c => c.Status == DoneCriteriaStatus.Blocked).Select(c => c.CriteriaId).ToList();

        var status = blocked.Count > 0
            ? FinalCheckStatus.Blocked
            : missing.Count > 0
                ? FinalCheckStatus.Partial
                : FinalCheckStatus.Complete;

        var satisfiedRequired = required.Count(c => c.Status == DoneCriteriaStatus.Satisfied);
        var completeness = required.Count == 0 ? 1m : Math.Round((decimal)satisfiedRequired / required.Count, 4);

        var evidenceDigest = new
        {
            summaryTables = state.StepResults.Values
                .Where(r => r.LlmPayload != null)
                .Select(r => new { r.StepId, r.StepType, r.LlmPayload }),
            metrics = state.StepResults.Values.Select(r => new { r.StepId, r.Metrics }),
            llmPayload = state.StepResults.Values.Select(r => new { r.StepId, r.LlmPayload })
        };

        return new AgentFinalCheckResult(
            Guid.NewGuid(),
            state.Plan.PlanId,
            status,
            criteria,
            missing,
            blocked,
            evidenceDigest,
            DateTime.UtcNow,
            completeness);
    }
}
