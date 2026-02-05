using System.Text.Json;
using MindixDb.Domain.Agents;

namespace MindixDb.Application.Agents;

public sealed class ControllerDecisionEnvelope
{
    public Plan? Plan { get; set; }
    public PlanHistory? PlanHistory { get; set; }
    public JsonElement? PlanRaw { get; set; }
    public List<ControllerDecision> ControllerDecisions { get; set; } = new();
    public AgentState State { get; set; } = AgentState.Running;
    public AskUserQuestion? AskUserQuestion { get; set; }
    public int AskUserCycles { get; set; }
    public FinalCheck? FinalCheck { get; set; }
}

public static class ControllerDecisionStore
{
    public static string AppendDecision(string? aiAnswer, Plan plan, PlanHistory planHistory, ControllerDecision decision)
    {
        var envelope = new ControllerDecisionEnvelope();

        if (string.IsNullOrWhiteSpace(aiAnswer))
        {
            envelope.Plan = plan;
            envelope.PlanHistory = planHistory;
            envelope.ControllerDecisions.Add(decision);
            return JsonSerializer.Serialize(envelope, AgentJsonOptions.Default);
        }

        try
        {
            using var doc = JsonDocument.Parse(aiAnswer);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("controllerDecisions", out _))
            {
                envelope = JsonSerializer.Deserialize<ControllerDecisionEnvelope>(aiAnswer, AgentJsonOptions.Default)
                           ?? new ControllerDecisionEnvelope();
                envelope.Plan = plan;
                envelope.PlanHistory = planHistory;
                envelope.ControllerDecisions.Add(decision);
                return JsonSerializer.Serialize(envelope, AgentJsonOptions.Default);
            }

            envelope.PlanRaw = root.Clone();
            envelope.Plan = plan;
            envelope.PlanHistory = planHistory;
            envelope.ControllerDecisions.Add(decision);
            return JsonSerializer.Serialize(envelope, AgentJsonOptions.Default);
        }
        catch (JsonException)
        {
            envelope.PlanRaw = JsonSerializer.SerializeToElement(new { raw = aiAnswer });
            envelope.Plan = plan;
            envelope.PlanHistory = planHistory;
            envelope.ControllerDecisions.Add(decision);
            return JsonSerializer.Serialize(envelope, AgentJsonOptions.Default);
        }
    }

    public static string UpdatePlanSnapshot(string? aiAnswer, Plan plan, PlanHistory planHistory)
    {
        if (string.IsNullOrWhiteSpace(aiAnswer))
        {
            return JsonSerializer.Serialize(new ControllerDecisionEnvelope
            {
                Plan = plan,
                PlanHistory = planHistory
            }, AgentJsonOptions.Default);
        }

        try
        {
            var envelope = JsonSerializer.Deserialize<ControllerDecisionEnvelope>(aiAnswer, AgentJsonOptions.Default)
                           ?? new ControllerDecisionEnvelope();
            envelope.Plan = plan;
            envelope.PlanHistory = planHistory;
            return JsonSerializer.Serialize(envelope, AgentJsonOptions.Default);
        }
        catch (JsonException)
        {
            return JsonSerializer.Serialize(new ControllerDecisionEnvelope
            {
                Plan = plan,
                PlanHistory = planHistory,
                PlanRaw = JsonSerializer.SerializeToElement(new { raw = aiAnswer })
            }, AgentJsonOptions.Default);
        }
    }

    public static string UpdateAskUserState(
        string? aiAnswer,
        Plan plan,
        PlanHistory planHistory,
        AgentState state,
        AskUserQuestion? question,
        int cycles)
    {
        var envelope = TryGetEnvelope(aiAnswer) ?? new ControllerDecisionEnvelope();
        envelope.Plan = plan;
        envelope.PlanHistory = planHistory;
        envelope.State = state;
        envelope.AskUserQuestion = question;
        envelope.AskUserCycles = cycles;
        return JsonSerializer.Serialize(envelope, AgentJsonOptions.Default);
    }

    public static string UpdateFinalCheck(
        string? aiAnswer,
        Plan plan,
        PlanHistory planHistory,
        FinalCheck finalCheck,
        AgentState state)
    {
        var envelope = TryGetEnvelope(aiAnswer) ?? new ControllerDecisionEnvelope();
        envelope.Plan = plan;
        envelope.PlanHistory = planHistory;
        envelope.FinalCheck = finalCheck;
        envelope.State = state;
        return JsonSerializer.Serialize(envelope, AgentJsonOptions.Default);
    }

    public static ControllerDecisionEnvelope? TryGetEnvelope(string? aiAnswer)
    {
        if (string.IsNullOrWhiteSpace(aiAnswer))
            return null;

        try
        {
            return JsonSerializer.Deserialize<ControllerDecisionEnvelope>(aiAnswer, AgentJsonOptions.Default);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
