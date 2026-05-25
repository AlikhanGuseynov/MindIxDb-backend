public sealed class AgentRuntimeOptions
{
    public bool UseAgent { get; set; }
    public bool EnableAutonomousAnalyst { get; set; } = true;
    public bool EnableAnalyticalMemory { get; set; }
    public bool EnableAnalyticalMessageMetadata { get; set; } = true;
    public bool EnableStrictValidationGates { get; set; } = true;
    public string Mode { get; set; } = "standard";
    public int MaxIterations { get; set; } = 8;
    public int MaxRecoverableFailures { get; set; } = 2;
    public double MinConfidenceToFinish { get; set; } = 0.8;
    public Dictionary<string, AgentRuntimeModeOptions> Modes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public AgentRuntimeModeOptions ResolveCurrentMode()
    {
        if (!string.IsNullOrWhiteSpace(Mode) &&
            Modes.TryGetValue(Mode, out var configuredMode))
        {
            return configuredMode;
        }

        return new AgentRuntimeModeOptions
        {
            MaxIterations = MaxIterations,
            MaxSqlQueries = MaxIterations,
            MaxRecoverableFailures = MaxRecoverableFailures,
            MinConfidenceToFinish = MinConfidenceToFinish,
            RequireDataProfileForMetricClaims = false,
            RequireValidationForHighConfidence = false,
            AllowUserClarification = true
        };
    }
}

public sealed class AgentRuntimeModeOptions
{
    public int MaxIterations { get; set; }
    public int MaxSqlQueries { get; set; }
    public int MaxRecoverableFailures { get; set; }
    public double MinConfidenceToFinish { get; set; }
    public bool RequireDataProfileForMetricClaims { get; set; }
    public bool RequireValidationForHighConfidence { get; set; }
    public bool AllowUserClarification { get; set; } = true;
}
