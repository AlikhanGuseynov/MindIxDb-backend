public sealed class AgentRuntimeOptions
{
    public bool UseAgent { get; set; }
    public int MaxIterations { get; set; } = 6;
    public int MaxRecoverableFailures { get; set; } = 2;
    public double MinConfidenceToFinish { get; set; } = 0.8;
}
