public class GetScriptsOverviewReqDto
{
    public string? Query { get; set; }
    public string? ProjectId { get; set; }
    public int LimitPerProject { get; set; } = 50;
}
