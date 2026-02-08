namespace MindIxDb.Application.Orchestration;

/// <summary>
/// AI decision after ExecuteSql step execution.
/// </summary>
public sealed class DecisionResponse
{
    public string Decision { get; set; } = "CONTINUE"; // CONTINUE | REPLAN | ASK_USER
    public string Reason { get; set; } = string.Empty;
    public AskUserPayload? AskUser { get; set; }
    public List<ReplanOp>? ReplanOps { get; set; }
}

public sealed class AskUserPayload
{
    public string Text { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}

/// <summary>
/// Replan operation to modify remaining steps.
/// </summary>
public sealed class ReplanOp
{
    public string Op { get; set; } = string.Empty; // addStep | replaceStep | skipStep
    public string? TargetStepId { get; set; } // For replaceStep/skipStep
    public string? InsertAfterStepId { get; set; } // For addStep
    public Step? NewStep { get; set; } // For addStep/replaceStep
}
