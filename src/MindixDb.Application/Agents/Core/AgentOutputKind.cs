namespace MindixDb.Application.Agents.Core;

public static class AgentOutputKind
{
    public const string Intent = "Intent";
    public const string SchemaContext = "SchemaContext";
    public const string GeneratedSql = "GeneratedSql";
    public const string ValidatedSql = "ValidatedSql";
    public const string QueryResult = "QueryResult";
    public const string FinalResponse = "FinalResponse";
    public const string Other = "Other";
}
