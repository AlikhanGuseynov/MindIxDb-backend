public class GetScriptsOverviewResDto
{
    public List<ProjectScriptsGroupResDto> Projects { get; set; } = new();
    public OverviewCountsResDto TotalCounts { get; set; } = new();
}

public class OverviewCountsResDto
{
    public int Projects { get; set; }
    public int Scripts { get; set; }
}

public class ProjectScriptsGroupResDto
{
    public ProjectSummaryResDto Project { get; set; } = null!;
    public ProjectPersonalScriptsResDto Personal { get; set; } = new();
    public List<ScriptSummaryResDto> ProjectWide { get; set; } = new();
    public ScriptGroupCountsResDto Counts { get; set; } = new();
}

public class ProjectSummaryResDto
{
    public string Id { get; set; } = null!;
    public string Name { get; set; } = null!;
}

public class ProjectPersonalScriptsResDto
{
    public List<ScriptSummaryResDto> CreatedByMe { get; set; } = new();
    public List<ScriptSummaryResDto> SharedWithMe { get; set; } = new();
}

public class ScriptGroupCountsResDto
{
    public int CreatedByMe { get; set; }
    public int SharedWithMe { get; set; }
    public int ProjectWide { get; set; }
}

public class ScriptSummaryResDto
{
    public string Id { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string? Description { get; set; }
    public SavedScriptVisibility Visibility { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? LastExecutedAt { get; set; }
}
