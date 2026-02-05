using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MindixDb.Domain.Agents;

namespace MindixDb.Application.Agents;

public sealed class ControllerV2 : IController
{
    private readonly IAiProviderFactory _aiFactory;
    private readonly ControllerPromptBuilderV2 _promptBuilder;
    private readonly ControllerResponseValidator _validator;
    private readonly ControllerV1 _fallback;
    private readonly ILogger<ControllerV2> _logger;
    private readonly int _timeoutMs;
    private readonly int _maxRetries;

    public ControllerV2(
        IAiProviderFactory aiFactory,
        ControllerPromptBuilderV2 promptBuilder,
        ControllerResponseValidator validator,
        ControllerV1 fallback,
        ILogger<ControllerV2> logger,
        IConfiguration config)
    {
        _aiFactory = aiFactory;
        _promptBuilder = promptBuilder;
        _validator = validator;
        _fallback = fallback;
        _logger = logger;
        _timeoutMs = config.GetValue("Chat:ControllerTimeoutMs", 2500);
        _maxRetries = config.GetValue("Chat:ControllerMaxRetries", 1);
    }

    public ControllerDecision Decide(ControllerInput input)
    {
        var prompt = TryBuildPrompt(input, out var promptError);
        if (prompt == null)
            return Fallback(input, promptError ?? "prompt_limit");

        var attempt = 0;
        while (true)
        {
            attempt++;
            var provider = _aiFactory.GetProvider(AiModel.Gpt41Mini);
            var start = Stopwatch.GetTimestamp();
            try
            {
                using var cts = new CancellationTokenSource(_timeoutMs);
                var response = provider.GenerateAnswerAsync(prompt, cts.Token).GetAwaiter().GetResult();
                var elapsedMs = GetElapsedMs(start);

                var validation = _validator.Validate(response);
                if (!validation.IsValid || validation.Decision == null)
                {
                    var reason = MapValidationReason(validation.Error);
                    _logger.LogWarning("controller_decision_source=fallback_v1 fallback_reason={Reason}", reason);
                    Activity.Current?.SetTag("controller.decision_source", "fallback_v1");
                    Activity.Current?.SetTag("controller.fallback_reason", reason);
                    Activity.Current?.SetTag("controller.latency_ms", elapsedMs);
                    return _fallback.Decide(input);
                }

                var decision = validation.Decision;
                if (decision.AskUser != null)
                {
                    if (string.IsNullOrWhiteSpace(decision.AskUser.QuestionId))
                        decision.AskUser.QuestionId = Guid.NewGuid().ToString();
                    if (decision.AskUser.CreatedAtUtc == default)
                        decision.AskUser.CreatedAtUtc = DateTime.UtcNow;
                }

                _logger.LogInformation("controller_decision_source=v2 decision={Decision}", decision.Decision);
                Activity.Current?.SetTag("controller.decision_source", "v2");
                Activity.Current?.SetTag("controller.decision", decision.Decision.ToString());
                Activity.Current?.SetTag("controller.latency_ms", elapsedMs);
                return decision;
            }
            catch (OperationCanceledException)
            {
                if (attempt <= _maxRetries)
                {
                    _logger.LogWarning("controller_v2_retry timeout attempt={Attempt}", attempt);
                    continue;
                }

                return Fallback(input, "timeout", GetElapsedMs(start));
            }
            catch (HttpRequestException)
            {
                if (attempt <= _maxRetries)
                {
                    _logger.LogWarning("controller_v2_retry network_error attempt={Attempt}", attempt);
                    continue;
                }

                return Fallback(input, "retry_exceeded", GetElapsedMs(start));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "ControllerV2 LLM call failed, falling back to ControllerV1.");
                return Fallback(input, "exception", GetElapsedMs(start));
            }
        }
    }

    private string? TryBuildPrompt(ControllerInput input, out string? error)
    {
        error = null;
        try
        {
            return _promptBuilder.BuildPrompt(input);
        }
        catch (ControlledException ex)
        {
            error = ex.Message;
            _logger.LogWarning("controller_decision_source=fallback_v1 fallback_reason=prompt_limit");
            Activity.Current?.SetTag("controller.decision_source", "fallback_v1");
            Activity.Current?.SetTag("controller.fallback_reason", "prompt_limit");
            return null;
        }
    }

    private ControllerDecision Fallback(ControllerInput input, string reason, double? latencyMs = null)
    {
        _logger.LogWarning("controller_decision_source=fallback_v1 fallback_reason={Reason}", reason);
        Activity.Current?.SetTag("controller.decision_source", "fallback_v1");
        Activity.Current?.SetTag("controller.fallback_reason", reason);
        if (latencyMs.HasValue)
            Activity.Current?.SetTag("controller.latency_ms", latencyMs.Value);
        return _fallback.Decide(input);
    }

    private static string MapValidationReason(string? error)
    {
        return error switch
        {
            "invalid_json" => "invalid_json",
            "forbidden_tokens" => "forbidden_token",
            "empty_response" => "invalid_json",
            "unexpected_fields" => "schema_violation",
            "root_not_object" => "schema_violation",
            "missing_decision" => "schema_violation",
            "invalid_decision" => "schema_violation",
            "missing_reason" => "schema_violation",
            "empty_reason" => "schema_violation",
            "replan_missing_ops" => "schema_violation",
            "replan_has_other_fields" => "schema_violation",
            "invalid_replan_ops" => "schema_violation",
            "ask_user_missing" => "schema_violation",
            "ask_user_has_other_fields" => "schema_violation",
            "invalid_ask_user" => "schema_violation",
            "stop_missing" => "schema_violation",
            "stop_has_other_fields" => "schema_violation",
            "invalid_stop" => "schema_violation",
            "continue_has_extra_fields" => "schema_violation",
            _ => "schema_violation"
        };
    }

    private static double GetElapsedMs(long startTimestamp)
    {
        return (Stopwatch.GetTimestamp() - startTimestamp) * 1000.0 / Stopwatch.Frequency;
    }
}
