namespace MindixDb.Application.Agents.Core;

public enum AgentStepType
{
    DetectIntent,
    FindSchemaContext,
    GenerateSql,
    ValidateSql,
    ExecuteSql,
    SummarizeResult
}
