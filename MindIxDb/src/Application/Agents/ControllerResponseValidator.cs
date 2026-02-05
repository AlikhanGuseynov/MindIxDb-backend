using System.Text.Json;
using MindixDb.Domain.Agents;

namespace MindixDb.Application.Agents;

public sealed class ControllerResponseValidationResult
{
    public bool IsValid { get; init; }
    public string? Error { get; init; }
    public ControllerDecision? Decision { get; init; }
}

public sealed class ControllerResponseValidator
{
    private static readonly HashSet<string> AllowedRootProps = new(StringComparer.OrdinalIgnoreCase)
    {
        "decision",
        "reason",
        "replanOps",
        "askUser",
        "stop"
    };

    private static readonly HashSet<string> AllowedReplanOpProps = new(StringComparer.OrdinalIgnoreCase)
    {
        "type",
        "triggerStepId",
        "reason",
        "payload"
    };

    private static readonly HashSet<string> AllowedPayloadProps = new(StringComparer.OrdinalIgnoreCase)
    {
        "afterStepId",
        "targetStepId",
        "step",
        "expectedOutput"
    };

    private static readonly HashSet<string> AllowedAskUserProps = new(StringComparer.OrdinalIgnoreCase)
    {
        "text",
        "reason",
        "relatedStepId",
        "options"
    };

    private static readonly HashSet<string> AllowedStopProps = new(StringComparer.OrdinalIgnoreCase)
    {
        "status",
        "why"
    };

    private static readonly HashSet<string> AllowedPlanStepProps = new(StringComparer.OrdinalIgnoreCase)
    {
        "stepId",
        "type",
        "title",
        "intent",
        "expectedOutput",
        "status",
        "dependsOn",
        "dataVolume"
    };

    private static readonly string[] ForbiddenTokens =
    [
        "select",
        "sql",
        "join",
        "update",
        "delete",
        "insert",
        "drop",
        "alter",
        "truncate",
        "merge",
        "copy"
    ];

    public ControllerResponseValidationResult Validate(string responseJson)
    {
        if (string.IsNullOrWhiteSpace(responseJson))
            return Invalid("empty_response");

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(responseJson);
        }
        catch (JsonException)
        {
            return Invalid("invalid_json");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Invalid("root_not_object");

            if (HasUnexpectedProperties(root, AllowedRootProps))
                return Invalid("unexpected_fields");

            if (ContainsForbiddenTokens(root))
                return Invalid("forbidden_tokens");

            if (!root.TryGetProperty("decision", out var decisionEl) || decisionEl.ValueKind != JsonValueKind.String)
                return Invalid("missing_decision");

            var decisionText = decisionEl.GetString() ?? string.Empty;
            if (!TryParseDecision(decisionText, out var decisionType))
                return Invalid("invalid_decision");

            if (!root.TryGetProperty("reason", out var reasonEl) || reasonEl.ValueKind != JsonValueKind.String)
                return Invalid("missing_reason");

            var reason = reasonEl.GetString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(reason))
                return Invalid("empty_reason");

            var decision = new ControllerDecision
            {
                Decision = decisionType,
                Reason = reason
            };

            var hasReplanOps = root.TryGetProperty("replanOps", out var replanOpsEl) &&
                               replanOpsEl.ValueKind != JsonValueKind.Null;
            var hasAskUser = root.TryGetProperty("askUser", out var askUserEl) &&
                             askUserEl.ValueKind != JsonValueKind.Null;
            var hasStop = root.TryGetProperty("stop", out var stopEl) &&
                          stopEl.ValueKind != JsonValueKind.Null;

            switch (decisionType)
            {
                case ControllerDecisionType.Replan:
                    if (!hasReplanOps || replanOpsEl.ValueKind != JsonValueKind.Array)
                        return Invalid("replan_missing_ops");
                    if (hasAskUser || hasStop)
                        return Invalid("replan_has_other_fields");

                    var ops = ValidateReplanOps(replanOpsEl);
                    if (ops == null)
                        return Invalid("invalid_replan_ops");
                    decision.ReplanOps = ops;
                    break;
                case ControllerDecisionType.AskUser:
                    if (!hasAskUser || askUserEl.ValueKind != JsonValueKind.Object)
                        return Invalid("ask_user_missing");
                    if (hasReplanOps || hasStop)
                        return Invalid("ask_user_has_other_fields");

                    var askUser = ValidateAskUser(askUserEl);
                    if (askUser == null)
                        return Invalid("invalid_ask_user");
                    decision.AskUser = askUser;
                    break;
                case ControllerDecisionType.Stop:
                    if (!hasStop || stopEl.ValueKind != JsonValueKind.Object)
                        return Invalid("stop_missing");
                    if (hasReplanOps || hasAskUser)
                        return Invalid("stop_has_other_fields");

                    var stopInfo = ValidateStop(stopEl);
                    if (stopInfo == null)
                        return Invalid("invalid_stop");
                    decision.Stop = stopInfo;
                    break;
                case ControllerDecisionType.Continue:
                    if (hasReplanOps || hasAskUser || hasStop)
                        return Invalid("continue_has_extra_fields");
                    break;
            }

            return new ControllerResponseValidationResult
            {
                IsValid = true,
                Decision = decision
            };
        }
    }

    private static List<PlanOp>? ValidateReplanOps(JsonElement replanOpsEl)
    {
        var ops = new List<PlanOp>();
        var count = 0;

        foreach (var opEl in replanOpsEl.EnumerateArray())
        {
            count++;
            if (count > 3)
                return null;

            if (opEl.ValueKind != JsonValueKind.Object)
                return null;
            if (HasUnexpectedProperties(opEl, AllowedReplanOpProps))
                return null;

            if (!opEl.TryGetProperty("type", out var typeEl) || typeEl.ValueKind != JsonValueKind.String)
                return null;

            var typeText = typeEl.GetString() ?? string.Empty;
            if (!TryParsePlanOpType(typeText, out var opType))
                return null;

            if (!opEl.TryGetProperty("payload", out var payloadEl) || payloadEl.ValueKind != JsonValueKind.Object)
                return null;
            if (HasUnexpectedProperties(payloadEl, AllowedPayloadProps))
                return null;

            var payload = new PlanOpPayload();
            if (payloadEl.TryGetProperty("afterStepId", out var afterEl) && afterEl.ValueKind == JsonValueKind.String)
                payload.AfterStepId = afterEl.GetString();
            if (payloadEl.TryGetProperty("targetStepId", out var targetEl) && targetEl.ValueKind == JsonValueKind.String)
                payload.TargetStepId = targetEl.GetString();
            if (payloadEl.TryGetProperty("expectedOutput", out var expectedEl) && expectedEl.ValueKind == JsonValueKind.String)
                payload.ExpectedOutput = expectedEl.GetString();

            if (payloadEl.TryGetProperty("step", out var stepEl) && stepEl.ValueKind == JsonValueKind.Object)
            {
                if (HasUnexpectedProperties(stepEl, AllowedPlanStepProps))
                    return null;

                var step = ParsePlanStep(stepEl);
                if (step == null)
                    return null;

                payload.Step = step;
            }

            if (!ValidatePayloadForType(opType, payload))
                return null;

            var op = new PlanOp
            {
                OpId = Guid.NewGuid().ToString(),
                Type = opType,
                TriggerStepId = opEl.TryGetProperty("triggerStepId", out var triggerEl) && triggerEl.ValueKind == JsonValueKind.String
                    ? triggerEl.GetString()
                    : null,
                Reason = opEl.TryGetProperty("reason", out var reasonEl) && reasonEl.ValueKind == JsonValueKind.String
                    ? reasonEl.GetString()
                    : null,
                Payload = payload,
                TimestampUtc = DateTime.UtcNow
            };

            if (string.IsNullOrWhiteSpace(op.TriggerStepId))
                return null;

            ops.Add(op);
        }

        return ops.Count == 0 ? null : ops;
    }

    private static AskUserQuestion? ValidateAskUser(JsonElement askUserEl)
    {
        if (HasUnexpectedProperties(askUserEl, AllowedAskUserProps))
            return null;

        if (!askUserEl.TryGetProperty("text", out var textEl) || textEl.ValueKind != JsonValueKind.String)
            return null;
        if (!askUserEl.TryGetProperty("reason", out var reasonEl) || reasonEl.ValueKind != JsonValueKind.String)
            return null;
        if (!askUserEl.TryGetProperty("relatedStepId", out var relatedEl) || relatedEl.ValueKind != JsonValueKind.String)
            return null;

        var text = textEl.GetString() ?? string.Empty;
        var reason = reasonEl.GetString() ?? string.Empty;
        var related = relatedEl.GetString() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(reason) || string.IsNullOrWhiteSpace(related))
            return null;

        if (!IsAllowedAskUserReason(reason))
            return null;

        var question = new AskUserQuestion
        {
            Text = text,
            Reason = reason,
            RelatedStepId = related
        };

        if (askUserEl.TryGetProperty("options", out var optionsEl) && optionsEl.ValueKind == JsonValueKind.Array)
        {
            question.Options = optionsEl.EnumerateArray()
                .Where(opt => opt.ValueKind == JsonValueKind.String)
                .Select(opt => opt.GetString() ?? string.Empty)
                .Where(opt => !string.IsNullOrWhiteSpace(opt))
                .ToList();
        }

        return question;
    }

    private static bool IsAllowedAskUserReason(string value)
    {
        var normalized = value.Trim().ToLowerInvariant();
        return normalized is "ambiguous" or "missing_data" or "clarification";
    }

    private static ControllerStopInfo? ValidateStop(JsonElement stopEl)
    {
        if (HasUnexpectedProperties(stopEl, AllowedStopProps))
            return null;

        if (!stopEl.TryGetProperty("status", out var statusEl) || statusEl.ValueKind != JsonValueKind.String)
            return null;
        if (!stopEl.TryGetProperty("why", out var whyEl) || whyEl.ValueKind != JsonValueKind.String)
            return null;

        var statusText = statusEl.GetString() ?? string.Empty;
        if (!TryParseFinalCheckStatus(statusText, out var status))
            return null;

        var why = whyEl.GetString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(why))
            return null;

        return new ControllerStopInfo
        {
            Status = status,
            Why = why
        };
    }

    private static PlanStep? ParsePlanStep(JsonElement stepEl)
    {
        if (!stepEl.TryGetProperty("stepId", out var stepIdEl) || stepIdEl.ValueKind != JsonValueKind.String)
            return null;
        if (!stepEl.TryGetProperty("type", out var typeEl) || typeEl.ValueKind != JsonValueKind.String)
            return null;
        if (!stepEl.TryGetProperty("title", out var titleEl) || titleEl.ValueKind != JsonValueKind.String)
            return null;
        if (!stepEl.TryGetProperty("intent", out var intentEl) || intentEl.ValueKind != JsonValueKind.String)
            return null;
        if (!stepEl.TryGetProperty("expectedOutput", out var outputEl) || outputEl.ValueKind != JsonValueKind.String)
            return null;
        if (!stepEl.TryGetProperty("status", out var statusEl) || statusEl.ValueKind != JsonValueKind.String)
            return null;

        var stepId = stepIdEl.GetString() ?? string.Empty;
        var type = typeEl.GetString() ?? string.Empty;
        var title = titleEl.GetString() ?? string.Empty;
        var intent = intentEl.GetString() ?? string.Empty;
        var expectedOutput = outputEl.GetString() ?? string.Empty;
        var statusText = statusEl.GetString() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(stepId)
            || string.IsNullOrWhiteSpace(type)
            || string.IsNullOrWhiteSpace(title)
            || string.IsNullOrWhiteSpace(intent)
            || string.IsNullOrWhiteSpace(expectedOutput))
            return null;

        if (!TryParsePlanStepStatus(statusText, out var status))
            return null;

        var step = new PlanStep
        {
            StepId = stepId,
            Type = type,
            Title = title,
            Intent = intent,
            ExpectedOutput = expectedOutput,
            Status = status
        };

        if (stepEl.TryGetProperty("dependsOn", out var dependsEl) && dependsEl.ValueKind == JsonValueKind.Array)
        {
            step.DependsOn = dependsEl.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString() ?? string.Empty)
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .ToList();
        }

        if (stepEl.TryGetProperty("dataVolume", out var dataVolumeEl) && dataVolumeEl.ValueKind == JsonValueKind.String)
        {
            if (TryParseDataVolume(dataVolumeEl.GetString() ?? string.Empty, out var dataVolume))
                step.DataVolume = dataVolume;
        }

        return step;
    }

    private static bool ValidatePayloadForType(PlanOpType type, PlanOpPayload payload)
    {
        return type switch
        {
            PlanOpType.AddStep => !string.IsNullOrWhiteSpace(payload.AfterStepId) && payload.Step != null,
            PlanOpType.ReplaceStep => !string.IsNullOrWhiteSpace(payload.TargetStepId) && payload.Step != null,
            PlanOpType.SkipStep => !string.IsNullOrWhiteSpace(payload.TargetStepId),
            PlanOpType.UpdateExpectedOutput => !string.IsNullOrWhiteSpace(payload.TargetStepId)
                                              && !string.IsNullOrWhiteSpace(payload.ExpectedOutput),
            _ => false
        };
    }

    private static bool HasUnexpectedProperties(JsonElement element, HashSet<string> allowed)
    {
        foreach (var prop in element.EnumerateObject())
        {
            if (!allowed.Contains(prop.Name))
                return true;
        }

        return false;
    }

    private static bool ContainsForbiddenTokens(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                var value = element.GetString() ?? string.Empty;
                return ContainsForbiddenToken(value);
            case JsonValueKind.Array:
                foreach (var child in element.EnumerateArray())
                {
                    if (ContainsForbiddenTokens(child))
                        return true;
                }
                break;
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    if (ContainsForbiddenTokens(prop.Value))
                        return true;
                }
                break;
        }

        return false;
    }

    private static bool ContainsForbiddenToken(string value)
    {
        foreach (var token in ForbiddenTokens)
        {
            if (value.Contains(token, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool TryParseDecision(string value, out ControllerDecisionType decision)
    {
        var normalized = value.Trim().ToUpperInvariant();
        decision = normalized switch
        {
            "CONTINUE" => ControllerDecisionType.Continue,
            "REPLAN" => ControllerDecisionType.Replan,
            "ASK_USER" => ControllerDecisionType.AskUser,
            "STOP" => ControllerDecisionType.Stop,
            _ => default
        };

        return normalized is "CONTINUE" or "REPLAN" or "ASK_USER" or "STOP";
    }

    private static bool TryParsePlanOpType(string value, out PlanOpType type)
    {
        var normalized = value.Trim().ToLowerInvariant();
        type = normalized switch
        {
            "addstep" => PlanOpType.AddStep,
            "replacestep" => PlanOpType.ReplaceStep,
            "skipstep" => PlanOpType.SkipStep,
            "updateexpectedoutput" => PlanOpType.UpdateExpectedOutput,
            _ => default
        };

        return normalized is "addstep" or "replacestep" or "skipstep" or "updateexpectedoutput";
    }

    private static bool TryParsePlanStepStatus(string value, out PlanStepStatus status)
    {
        var normalized = value.Trim().ToLowerInvariant();
        status = normalized switch
        {
            "pending" => PlanStepStatus.Pending,
            "inprogress" => PlanStepStatus.InProgress,
            "done" => PlanStepStatus.Done,
            "skipped" => PlanStepStatus.Skipped,
            "failed" => PlanStepStatus.Failed,
            _ => default
        };

        return normalized is "pending" or "inprogress" or "done" or "skipped" or "failed";
    }

    private static bool TryParseFinalCheckStatus(string value, out FinalCheckStatus status)
    {
        var normalized = value.Trim().ToUpperInvariant();
        status = normalized switch
        {
            "COMPLETE" => FinalCheckStatus.Complete,
            "PARTIAL" => FinalCheckStatus.Partial,
            "BLOCKED" => FinalCheckStatus.Blocked,
            _ => default
        };

        return normalized is "COMPLETE" or "PARTIAL" or "BLOCKED";
    }

    private static bool TryParseDataVolume(string value, out DataVolumeHint dataVolume)
    {
        var normalized = value.Trim().ToLowerInvariant();
        dataVolume = normalized switch
        {
            "small" => DataVolumeHint.Small,
            "medium" => DataVolumeHint.Medium,
            "large" => DataVolumeHint.Large,
            _ => default
        };

        return normalized is "small" or "medium" or "large";
    }

    private static ControllerResponseValidationResult Invalid(string reason)
    {
        return new ControllerResponseValidationResult
        {
            IsValid = false,
            Error = reason
        };
    }
}
