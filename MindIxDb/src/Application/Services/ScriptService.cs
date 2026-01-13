using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;
using MindIxDb.Infrastructure.Repositories;
using MindIxDb.Shared.Utils;

public class ScriptService : IScriptService
{
    private const int NameMaxLength = 200;
    private const int DescriptionMaxLength = 1000;
    private const int PreviewLimit = 30;
    private const int DefaultRowLimit = 200;
    private const int DefaultSearchLimit = 10;
    private const int MaxSearchLimit = 50;
    private const int DefaultOverviewLimit = 50;
    private const int MaxOverviewLimit = 100;

    private readonly IAccessGuard _accessGuard;
    private readonly AppDbContext _db;
    private readonly SqlExecutorFactory _executorFactory;
    private readonly IHashIdEncoder _hash;
    private readonly IScriptRepository _repo;

    public ScriptService(
        IScriptRepository repo,
        IAccessGuard accessGuard,
        IHashIdEncoder hash,
        AppDbContext db,
        SqlExecutorFactory executorFactory)
    {
        _repo = repo;
        _accessGuard = accessGuard;
        _hash = hash;
        _db = db;
        _executorFactory = executorFactory;
    }

    public async Task<CreateSavedScriptResDto> CreateAsync(long projectId, CreateSavedScriptReqDto dto, Guid userId)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);
        ValidateName(dto.Name, dto.Description);
        ValidateSql(dto.SqlText);

        var databaseId = _hash.Decode(dto.DatabaseId);
        var database = await _db.Databases.AsNoTracking().FirstOrDefaultAsync(d => d.Id == databaseId)
                       ?? throw new CustomException(ErrorCode.DatabaseNotFound);

        if (database.ProjectId != projectId)
            throw new CustomException(ErrorCode.Forbidden);

        var now = DateTime.UtcNow;
        var script = new SavedScript
        {
            OwnerUserId = userId,
            ProjectId = projectId,
            DatabaseId = databaseId,
            SqlText = dto.SqlText.Trim(),
            Name = dto.Name.Trim(),
            Description = NormalizeDescription(dto.Description),
            Visibility = dto.Visibility,
            Tags = NormalizeTags(dto.Tags),
            CreatedAt = now,
            UpdatedAt = now
        };

        await _repo.AddAsync(script);
        await _repo.SaveChangesAsync();

        return ToCreateDto(script);
    }

    public async Task<CreateSavedScriptResDto> GetByIdAsync(long projectId, long scriptId, Guid userId)
    {
        var script = await _repo.GetByIdAsync(scriptId)
                     ?? throw new CustomException(ErrorCode.SavedScriptNotFound);

        if (script.ProjectId != projectId)
            throw new CustomException(ErrorCode.SavedScriptNotFound);

        if (!await _accessGuard.CanViewScript(userId, script))
            throw new CustomException(ErrorCode.Forbidden);

        return ToCreateDto(script);
    }

    public async Task<UpdateSavedScriptResDto> UpdateMetadataAsync(
        long projectId,
        long scriptId,
        UpdateSavedScriptReqDto dto,
        Guid userId)
    {
        var script = await _repo.GetByIdAsync(scriptId)
                     ?? throw new CustomException(ErrorCode.SavedScriptNotFound);

        if (script.ProjectId != projectId)
            throw new CustomException(ErrorCode.SavedScriptNotFound);

        if (!await _accessGuard.CanEditScript(userId, script))
            throw new CustomException(ErrorCode.Forbidden);

        ValidateName(dto.Name, dto.Description);

        script.Name = dto.Name.Trim();
        script.Description = NormalizeDescription(dto.Description);
        script.Visibility = dto.Visibility;
        script.Tags = NormalizeTags(dto.Tags);
        script.UpdatedAt = DateTime.UtcNow;

        await _repo.SaveChangesAsync();

        return ToUpdateDto(script);
    }

    public async Task<RunSavedScriptResDto> RunAsync(long projectId, long scriptId, RunSavedScriptReqDto dto, Guid userId)
    {
        var script = await _repo.GetByIdAsync(scriptId)
                     ?? throw new CustomException(ErrorCode.SavedScriptNotFound);

        if (script.ProjectId != projectId)
            throw new CustomException(ErrorCode.SavedScriptNotFound);

        if (!await _accessGuard.CanExecuteScript(userId, script))
            throw new CustomException(ErrorCode.Forbidden);

        ValidateSql(script.SqlText);

        var database = await _db.Databases.AsNoTracking().FirstOrDefaultAsync(d => d.Id == script.DatabaseId)
                       ?? throw new CustomException(ErrorCode.DatabaseNotFound);

        if (database.ProjectId != projectId)
            throw new CustomException(ErrorCode.Forbidden);

        var sqlToRun = SqlGuard.EnsureSelectWithLimit(script.SqlText, DefaultRowLimit);
        var executor = _executorFactory.GetExecutor(database.Type);
        var tableJson = await executor.ExecuteAsync(script.DatabaseId, sqlToRun);

        var runResult = await BuildRunResultAsync(script, tableJson, projectId, script.DatabaseId);

        script.LastExecutedAt = DateTime.UtcNow;
        script.UpdatedAt = DateTime.UtcNow;

        await _repo.SaveChangesAsync();

        return runResult;
    }

    public async Task<SearchSavedScriptsResDto> SearchAutocompleteAsync(
        long projectId,
        SearchSavedScriptsReqDto dto,
        Guid userId)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        var limit = dto.Limit <= 0 ? DefaultSearchLimit : Math.Min(dto.Limit, MaxSearchLimit);
        var scripts = await _repo.SearchAsync(userId, projectId, dto.Query, limit);

        return new SearchSavedScriptsResDto
        {
            Items = scripts.Select(s => new SavedScriptSearchItemResDto
            {
                Id = _hash.Encode(s.Id),
                Name = s.Name,
                Description = s.Description,
                Visibility = s.Visibility
            }).ToList()
        };
    }

    public async Task<ShareSavedScriptResDto> ShareAsync(long projectId, long scriptId, ShareSavedScriptReqDto dto, Guid userId)
    {
        var script = await _repo.GetByIdWithSharesAsync(scriptId)
                     ?? throw new CustomException(ErrorCode.SavedScriptNotFound);

        if (script.ProjectId != projectId)
            throw new CustomException(ErrorCode.SavedScriptNotFound);

        if (!await _accessGuard.CanEditScript(userId, script))
            throw new CustomException(ErrorCode.Forbidden);

        foreach (var user in dto.AddUsers)
        {
            if (user.UserId == script.OwnerUserId)
                continue;

            var existing = script.SharedUsers.FirstOrDefault(s => s.UserId == user.UserId);
            if (existing == null)
            {
                script.SharedUsers.Add(new SavedScriptShare
                {
                    SavedScriptId = script.Id,
                    UserId = user.UserId,
                    AccessLevel = user.AccessLevel
                });
            }
            else
            {
                existing.AccessLevel = user.AccessLevel;
            }
        }

        if (dto.RemoveUsers.Count > 0)
        {
            script.SharedUsers.RemoveAll(s => dto.RemoveUsers.Contains(s.UserId));
        }

        if (dto.AddUsers.Count > 0)
            script.Visibility = SavedScriptVisibility.SharedUsers;

        script.UpdatedAt = DateTime.UtcNow;

        await _repo.SaveChangesAsync();

        return new ShareSavedScriptResDto
        {
            ScriptId = _hash.Encode(script.Id),
            SharedUsers = script.SharedUsers.Select(s => new SavedScriptShareResDto
            {
                UserId = s.UserId,
                AccessLevel = s.AccessLevel
            }).ToList()
        };
    }

    public async Task<GetScriptsOverviewResDto> GetOverviewAsync(Guid userId, GetScriptsOverviewReqDto dto)
    {
        var limitPerGroup = dto.LimitPerProject <= 0
            ? DefaultOverviewLimit
            : Math.Min(dto.LimitPerProject, MaxOverviewLimit);

        var projectQuery = _db.ProjectMembers
            .AsNoTracking()
            .Where(pm => pm.UserId == userId)
            .Join(_db.Projects, pm => pm.ProjectId, project => project.Id,
                (pm, project) => new { project.Id, project.Name })
            .Distinct();

        if (!string.IsNullOrWhiteSpace(dto.ProjectId))
        {
            var projectId = _hash.Decode(dto.ProjectId);
            projectQuery = projectQuery.Where(p => p.Id == projectId);
        }

        var projects = await projectQuery.ToListAsync();

        if (projects.Count == 0)
        {
            return new GetScriptsOverviewResDto
            {
                Projects = new List<ProjectScriptsGroupResDto>(),
                TotalCounts = new OverviewCountsResDto { Projects = 0, Scripts = 0 }
            };
        }

        var projectIds = projects.Select(p => p.Id).ToList();
        var accessibleScripts = await _repo.GetAccessibleScriptsForUserAsync(userId, projectIds, dto.Query);

        var projectGroups = new List<ProjectScriptsGroupResDto>();

        foreach (var project in projects)
        {
            var scriptsForProject = accessibleScripts
                .Where(s => s.Script.ProjectId == project.Id)
                .ToList();

            var createdByMe = scriptsForProject
                .Where(s => s.Script.OwnerUserId == userId)
                .OrderByDescending(s => s.Script.UpdatedAt)
                .ToList();

            var sharedWithMe = scriptsForProject
                .Where(s => s.Script.Visibility == SavedScriptVisibility.SharedUsers
                            && s.IsSharedWithUser
                            && s.Script.OwnerUserId != userId)
                .OrderByDescending(s => s.Script.UpdatedAt)
                .ToList();

            var projectWide = scriptsForProject
                .Where(s => s.Script.Visibility == SavedScriptVisibility.Project)
                .OrderByDescending(s => s.Script.UpdatedAt)
                .ToList();

            var counts = new ScriptGroupCountsResDto
            {
                CreatedByMe = createdByMe.Count,
                SharedWithMe = sharedWithMe.Count,
                ProjectWide = projectWide.Count
            };

            // limitPerGroup ограничивает списки внутри каждого раздела (CreatedByMe/SharedWithMe/ProjectWide)
            var group = new ProjectScriptsGroupResDto
            {
                Project = new ProjectSummaryResDto
                {
                    Id = _hash.Encode(project.Id),
                    Name = project.Name
                },
                Personal = new ProjectPersonalScriptsResDto
                {
                    CreatedByMe = createdByMe
                        .Take(limitPerGroup)
                        .Select(item => ToSummaryDto(item.Script))
                        .ToList(),
                    SharedWithMe = sharedWithMe
                        .Take(limitPerGroup)
                        .Select(item => ToSummaryDto(item.Script))
                        .ToList()
                },
                ProjectWide = projectWide
                    .Take(limitPerGroup)
                    .Select(item => ToSummaryDto(item.Script))
                    .ToList(),
                Counts = counts
            };

            projectGroups.Add(group);
        }

        var totalCounts = new OverviewCountsResDto
        {
            Projects = projectGroups.Count,
            Scripts = projectGroups.Sum(group => group.Counts.CreatedByMe + group.Counts.SharedWithMe + group.Counts.ProjectWide)
        };

        return new GetScriptsOverviewResDto
        {
            Projects = projectGroups,
            TotalCounts = totalCounts
        };
    }

    private CreateSavedScriptResDto ToCreateDto(SavedScript script)
    {
        return new CreateSavedScriptResDto
        {
            Id = _hash.Encode(script.Id),
            ProjectId = _hash.Encode(script.ProjectId),
            DatabaseId = _hash.Encode(script.DatabaseId),
            SqlText = script.SqlText,
            Name = script.Name,
            Description = script.Description,
            Visibility = script.Visibility,
            Tags = DeserializeTags(script.Tags),
            CreatedAt = script.CreatedAt,
            UpdatedAt = script.UpdatedAt,
            LastExecutedAt = script.LastExecutedAt
        };
    }

    private UpdateSavedScriptResDto ToUpdateDto(SavedScript script)
    {
        return new UpdateSavedScriptResDto
        {
            Id = _hash.Encode(script.Id),
            ProjectId = _hash.Encode(script.ProjectId),
            DatabaseId = _hash.Encode(script.DatabaseId),
            SqlText = script.SqlText,
            Name = script.Name,
            Description = script.Description,
            Visibility = script.Visibility,
            Tags = DeserializeTags(script.Tags),
            CreatedAt = script.CreatedAt,
            UpdatedAt = script.UpdatedAt,
            LastExecutedAt = script.LastExecutedAt
        };
    }

    private ScriptSummaryResDto ToSummaryDto(SavedScript script)
    {
        return new ScriptSummaryResDto
        {
            Id = _hash.Encode(script.Id),
            Name = script.Name,
            Description = script.Description,
            Visibility = script.Visibility,
            UpdatedAt = script.UpdatedAt,
            LastExecutedAt = script.LastExecutedAt
        };
    }

    private async Task<RunSavedScriptResDto> BuildRunResultAsync(
        SavedScript script,
        string tableJson,
        long projectId,
        long databaseId)
    {
        using var doc = JsonDocument.Parse(tableJson);
        var root = doc.RootElement;

        if (root.TryGetProperty("error", out var errorEl))
        {
            var detail = root.TryGetProperty("detail", out var detailEl) ? detailEl.GetString() : null;
            var message = detail == null ? errorEl.GetString() : $"{errorEl.GetString()}: {detail}";
            throw new CustomException(ErrorCode.CustomText, message ?? "Ошибка выполнения SQL");
        }

        if (!root.TryGetProperty("columns", out var columnsEl))
            throw new CustomException(ErrorCode.CustomText, "ExecuteSql result missing 'columns'");

        if (!root.TryGetProperty("rows", out var rowsEl))
            throw new CustomException(ErrorCode.CustomText, "ExecuteSql result missing 'rows'");

        var rowCount =
            root.TryGetProperty("rowCount", out var rcEl) && rcEl.ValueKind == JsonValueKind.Number
                ? rcEl.GetInt32()
                : rowsEl.ValueKind == JsonValueKind.Array
                    ? rowsEl.GetArrayLength()
                    : 0;

        var truncated =
            (root.TryGetProperty("truncated", out var trEl) && trEl.ValueKind == JsonValueKind.True)
            || (trEl.ValueKind == JsonValueKind.False ? false : false);

        var preview = new List<object?[]>(PreviewLimit);

        if (rowsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in rowsEl.EnumerateArray().Take(PreviewLimit))
            {
                var arr = JsonSerializer.Deserialize<object?[]>(row.GetRawText()) ?? Array.Empty<object?>();
                preview.Add(arr);
            }
        }

        var columns = new List<SavedScriptTableColumnResDto>();
        if (columnsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var column in columnsEl.EnumerateArray())
            {
                if (!column.TryGetProperty("name", out var nameEl))
                    continue;

                columns.Add(new SavedScriptTableColumnResDto
                {
                    Name = nameEl.GetString() ?? string.Empty,
                    Type = column.TryGetProperty("type", out var typeEl) ? typeEl.GetString() ?? string.Empty : string.Empty
                });
            }
        }

        var result = new SavedScriptResult
        {
            Id = Guid.NewGuid(),
            SavedScriptId = script.Id,
            ProjectId = projectId,
            DatabaseId = databaseId,
            ColumnsJson = columnsEl.GetRawText(),
            RowsJson = rowsEl.GetRawText(),
            RowCount = rowCount,
            Truncated = truncated,
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddDays(7)
        };

        _db.SavedScriptResults.Add(result);
        await _db.SaveChangesAsync();

        return new RunSavedScriptResDto
        {
            ScriptId = _hash.Encode(script.Id),
            ProjectId = _hash.Encode(projectId),
            DatabaseId = _hash.Encode(databaseId),
            Name = script.Name,
            Visibility = script.Visibility,
            Columns = columns,
            TableRef = new SavedScriptTableRefResDto
            {
                ResultId = result.Id,
                Preview = preview,
                PreviewLimit = PreviewLimit,
                RowCount = rowCount,
                Truncated = truncated
            }
        };
    }

    private static void ValidateSql(string sql)
    {
        try
        {
            SqlGuard.EnsureSelectWithLimit(sql, DefaultRowLimit);
        }
        catch (Exception ex)
        {
            throw new CustomException(ErrorCode.InvalidSql, ex.Message);
        }
    }

    private static void ValidateName(string name, string? description)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new CustomException(ErrorCode.CustomText, "Название скрипта обязательно");

        if (name.Length > NameMaxLength)
            throw new CustomException(ErrorCode.CustomText, $"Название превышает {NameMaxLength} символов");

        if (description != null && description.Length > DescriptionMaxLength)
            throw new CustomException(ErrorCode.CustomText, $"Описание превышает {DescriptionMaxLength} символов");
    }

    private static string? NormalizeDescription(string? description)
    {
        return string.IsNullOrWhiteSpace(description) ? null : description.Trim();
    }

    private static string? NormalizeTags(List<string>? tags)
    {
        if (tags == null || tags.Count == 0)
            return null;

        var normalized = tags
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Select(tag => tag.Trim())
            .Where(tag => tag.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return normalized.Count == 0 ? null : JsonSerializer.Serialize(normalized);
    }

    private static List<string>? DeserializeTags(string? tags)
    {
        if (string.IsNullOrWhiteSpace(tags))
            return null;

        try
        {
            return JsonSerializer.Deserialize<List<string>>(tags);
        }
        catch
        {
            return null;
        }
    }
}
