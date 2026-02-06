using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MindIxDb.Application.Orchestration;
using MindIxDb.Domain.Entities;
using mindixdb.Infrastructure.DbContexts;

public interface IAgentExecutionStateStore
{
    Task SaveAsync(Guid messageId, long chatId, AgentExecutionState state, CancellationToken ct);
    Task<AgentExecutionState?> LoadAsync(Guid messageId, CancellationToken ct);
    Task SavePlanOpsAsync(string planId, IReadOnlyList<PlanHistoryOperation> ops, CancellationToken ct);
    Task SaveDecisionAsync(Guid messageId, string planId, AgentControllerDecision decision, CancellationToken ct);
    Task SaveFinalCheckAsync(Guid messageId, AgentFinalCheckResult result, CancellationToken ct);
    Task SaveReplanAtomicallyAsync(Guid messageId, long chatId, AgentExecutionState state, IReadOnlyList<PlanHistoryOperation> ops, CancellationToken ct);
}

public sealed class AgentExecutionStateStore : IAgentExecutionStateStore
{
    private readonly AppDbContext _db;

    public AgentExecutionStateStore(AppDbContext db)
    {
        _db = db;
    }

    public async Task SaveAsync(Guid messageId, long chatId, AgentExecutionState state, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(state);
        var entity = await _db.AgentExecutionStates.FirstOrDefaultAsync(x => x.MessageId == messageId, ct);
        if (entity == null)
        {
            entity = new AgentExecutionStateEntity
            {
                Id = Guid.NewGuid(),
                MessageId = messageId,
                ChatId = chatId,
                StateJson = json,
                PlanId = state.Plan.PlanId,
                PlanVersion = state.Plan.Version,
                Status = state.Plan.Status.ToString(),
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };
            _db.AgentExecutionStates.Add(entity);
        }
        else
        {
            entity.StateJson = json;
            entity.PlanId = state.Plan.PlanId;
            entity.PlanVersion = state.Plan.Version;
            entity.Status = state.Plan.Status.ToString();
            entity.UpdatedAtUtc = DateTime.UtcNow;
            _db.AgentExecutionStates.Update(entity);
        }

        await _db.SaveChangesAsync(ct);
    }

    public async Task<AgentExecutionState?> LoadAsync(Guid messageId, CancellationToken ct)
    {
        var entity = await _db.AgentExecutionStates.AsNoTracking().FirstOrDefaultAsync(x => x.MessageId == messageId, ct);
        if (entity == null) return null;
        return JsonSerializer.Deserialize<AgentExecutionState>(entity.StateJson);
    }

    public async Task SavePlanOpsAsync(string planId, IReadOnlyList<PlanHistoryOperation> ops, CancellationToken ct)
    {
        if (ops.Count == 0) return;

        foreach (var op in ops)
        {
            _db.PlanHistoryOps.Add(new PlanHistoryOpEntity
            {
                Id = op.OpId,
                PlanId = planId,
                PlanVersionBefore = op.PlanVersionBefore,
                PlanVersionAfter = op.PlanVersionAfter,
                TriggerStepId = op.TriggerStepId,
                OpType = op.OpType.ToString(),
                ReasonCode = op.ReasonCode,
                ReasonText = op.ReasonText,
                PayloadJson = op.PayloadJson,
                AppliedBy = op.AppliedBy,
                CreatedAtUtc = op.CreatedAtUtc
            });
        }

        await _db.SaveChangesAsync(ct);
    }

    public async Task SaveDecisionAsync(Guid messageId, string planId, AgentControllerDecision decision, CancellationToken ct)
    {
        _db.ControllerDecisions.Add(new ControllerDecisionEntity
        {
            Id = decision.DecisionId,
            MessageId = messageId,
            PlanId = planId,
            StepId = decision.StepId,
            Decision = decision.Decision.ToString(),
            ReasonsJson = JsonSerializer.Serialize(decision.Reasons),
            ReplanOpsJson = JsonSerializer.Serialize(decision.ReplanOps),
            AskUserPayloadJson = decision.AskUserPayload == null ? null : JsonSerializer.Serialize(decision.AskUserPayload),
            Source = decision.Source,
            CreatedAtUtc = decision.CreatedAtUtc
        });

        await _db.SaveChangesAsync(ct);
    }

    public async Task SaveFinalCheckAsync(Guid messageId, AgentFinalCheckResult result, CancellationToken ct)
    {
        _db.FinalChecks.Add(new FinalCheckEntity
        {
            Id = result.CheckId,
            MessageId = messageId,
            PlanId = result.PlanId,
            Status = result.Status.ToString(),
            CriteriaResultsJson = JsonSerializer.Serialize(result.CriteriaResults),
            MissingCriteriaJson = JsonSerializer.Serialize(result.MissingCriteria),
            BlockingReasonsJson = JsonSerializer.Serialize(result.BlockingReasons),
            EvidenceDigestJson = JsonSerializer.Serialize(result.EvidenceDigest),
            CompletenessScore = result.CompletenessScore,
            CreatedAtUtc = result.CreatedAtUtc
        });

        await _db.SaveChangesAsync(ct);
    }

    public async Task SaveReplanAtomicallyAsync(Guid messageId, long chatId, AgentExecutionState state,
        IReadOnlyList<PlanHistoryOperation> ops, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await SavePlanOpsAsync(state.Plan.PlanId, ops, ct);
        await SaveAsync(messageId, chatId, state, ct);
        await tx.CommitAsync(ct);
    }
}
