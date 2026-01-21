using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MindIxDb.Domain.Entities;
using MindIxDb.Domain.Enums;
using mindixdb.Infrastructure.DbContexts;

public class SchemaRevisionService : ISchemaRevisionService
{
    private readonly IAccessGuard _accessGuard;
    private readonly AppDbContext _db;
    private readonly IDatabaseService _databaseService;

    public SchemaRevisionService(
        IAccessGuard accessGuard,
        AppDbContext db,
        IDatabaseService databaseService)
    {
        _accessGuard = accessGuard;
        _db = db;
        _databaseService = databaseService;
    }

    public async Task<IReadOnlyList<TableSchemaDto>> GetPublishedSchemaAsync(long projectId, long databaseId, Guid userId)
    {
        await EnsureDatabaseExistsAsync(projectId, databaseId);
        await _accessGuard.EnsureProjectAccess(projectId, userId);
        var schema = await _databaseService.GetSchemaAsync(projectId, databaseId, userId);
        return schema;
    }

    public async Task<IReadOnlyList<TableSchemaDto>> GetDraftSchemaAsync(long projectId, long databaseId, Guid userId)
    {
        await EnsureDatabaseExistsAsync(projectId, databaseId);
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        var published = await _databaseService.GetSchemaAsync(projectId, databaseId, userId);
        var forkSchema = await ApplyForkChangesAsync(databaseId, userId, published);
        var draftChanges = await LoadDraftChangesAsync(databaseId, userId);
        return SchemaDraftApplier.Apply(forkSchema, draftChanges);
    }

    public async Task<IReadOnlyList<TableSchemaDto>> GetForkSchemaAsync(long projectId, long databaseId, Guid userId)
    {
        await EnsureDatabaseExistsAsync(projectId, databaseId);
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        var published = await _databaseService.GetSchemaAsync(projectId, databaseId, userId);
        return await ApplyForkChangesAsync(databaseId, userId, published);
    }

    public async Task<SchemaStateResDto> GetSchemaStateAsync(
        long projectId,
        long databaseId,
        Guid userId,
        string mode)
    {
        await EnsureDatabaseExistsAsync(projectId, databaseId);
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        var normalizedMode = NormalizeMode(mode);
        var published = await _databaseService.GetSchemaAsync(projectId, databaseId, userId);
        var globalVersionNumber = await GetCurrentGlobalVersionNumberAsync(databaseId);

        var fork = await LoadForkAsync(databaseId, userId);
        var forkSchema = await ApplyForkChangesAsync(databaseId, userId, published);
        var draftChanges = await LoadDraftChangesAsync(databaseId, userId);
        var draftSchema = SchemaDraftApplier.Apply(forkSchema, draftChanges);

        var draftBaseVersion = draftChanges.LastOrDefault()?.BasePublishedVersionNumber;
        var forkIsOutdated = fork != null && fork.BasePublishedVersionNumber != globalVersionNumber;
        var draftIsOutdated = draftBaseVersion.HasValue && draftBaseVersion.Value != globalVersionNumber;

        var publishedLayout = await LoadPublishedLayoutAsync(databaseId);
        var draftLayout = await LoadDraftLayoutAsync(databaseId, userId);
        var userDraftLayoutExists = draftLayout != null;

        var layout = normalizedMode switch
        {
            "draft" => draftLayout ?? publishedLayout,
            _ => publishedLayout
        };

        var schema = normalizedMode switch
        {
            "draft" => draftSchema,
            "fork" => forkSchema,
            _ => published
        };

        var appliedSchema = ApplyLayoutToSchema(schema, layout);

        return new SchemaStateResDto
        {
            Mode = normalizedMode,
            GlobalVersionNumber = globalVersionNumber,
            Fork = new ForkInfoDto
            {
                Exists = fork != null,
                BaseVersionNumber = fork?.BasePublishedVersionNumber,
                IsOutdated = fork != null ? forkIsOutdated : null,
                UpdatedAtUtc = fork?.UpdatedAtUtc
            },
            Draft = new DraftInfoDto
            {
                BaseVersionNumber = draftBaseVersion,
                IsOutdated = draftBaseVersion.HasValue ? draftIsOutdated : null,
                HasChanges = draftChanges.Count > 0
            },
            Schema = appliedSchema,
            Viewport = layout.Viewport,
            Nodes = layout.Nodes,
            UserDraftLayoutExists = userDraftLayoutExists
        };
    }

    public async Task<SchemaForkResDto> SaveDraftToForkAsync(
        long projectId,
        long databaseId,
        Guid userId,
        SaveDraftToForkReqDto req)
    {
        await EnsureDatabaseExistsAsync(projectId, databaseId);
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        var draftChanges = await LoadDraftChangesAsync(databaseId, userId);
        if (draftChanges.Count == 0)
        {
            throw new CustomException(ErrorCode.CustomText, "No draft changes to save.");
        }

        var now = DateTime.UtcNow;
        var currentVersion = await GetCurrentGlobalVersionNumberAsync(databaseId);
        var fork = await LoadForkAsync(databaseId, userId);

        if (fork == null)
        {
            fork = new SchemaFork
            {
                DatabaseId = databaseId,
                UserId = userId,
                BasePublishedVersionNumber = currentVersion,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            _db.SchemaForks.Add(fork);
            await _db.SaveChangesAsync();
        }

        foreach (var change in draftChanges)
        {
            var forkChange = new SchemaChange
            {
                DatabaseId = change.DatabaseId,
                UserId = change.UserId,
                Scope = SchemaChangeScope.Fork,
                ForkId = fork.Id,
                BasePublishedVersionNumber = currentVersion,
                TargetType = change.TargetType,
                TargetKey = change.TargetKey,
                TableName = change.TableName,
                ColumnName = change.ColumnName,
                Property = change.Property,
                OldValueJson = change.OldValueJson,
                NewValueJson = change.NewValueJson,
                IsPublished = false,
                IsCanceled = false,
                CreatedAtUtc = now
            };

            _db.SchemaChanges.Add(forkChange);
            change.IsCanceled = true;
        }

        fork.BasePublishedVersionNumber = currentVersion;
        fork.UpdatedAtUtc = now;

        await _db.SaveChangesAsync();

        return new SchemaForkResDto
        {
            Id = fork.Id,
            DatabaseId = fork.DatabaseId,
            UserId = fork.UserId,
            BasePublishedVersionNumber = fork.BasePublishedVersionNumber,
            UpdatedAtUtc = fork.UpdatedAtUtc
        };
    }

    public async Task UpsertDraftLayoutAsync(
        long projectId,
        long databaseId,
        Guid userId,
        UpsertLayoutReqDto req)
    {
        await EnsureDatabaseExistsAsync(projectId, databaseId);
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        var now = DateTime.UtcNow;
        var serializedViewport = JsonSerializer.Serialize(req.Viewport);
        var serializedNodes = JsonSerializer.Serialize(req.Nodes);

        var layout = await _db.SchemaLayoutDrafts
            .FirstOrDefaultAsync(l => l.DatabaseId == databaseId && l.UserId == userId);

        if (layout == null)
        {
            layout = new SchemaLayoutDraft
            {
                DatabaseId = databaseId,
                UserId = userId,
                ViewportJson = serializedViewport,
                NodesJson = serializedNodes,
                UpdatedAtUtc = now
            };
            _db.SchemaLayoutDrafts.Add(layout);
        }
        else
        {
            layout.ViewportJson = serializedViewport;
            layout.NodesJson = serializedNodes;
            layout.UpdatedAtUtc = now;
        }

        await _db.SaveChangesAsync();
    }

    public async Task<LayoutDto> GetPublishedLayoutAsync(long projectId, long databaseId, Guid userId)
    {
        await EnsureDatabaseExistsAsync(projectId, databaseId);
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        return (await LoadPublishedLayoutAsync(databaseId));
    }

    public async Task<LayoutDto> GetDraftLayoutAsync(long projectId, long databaseId, Guid userId)
    {
        await EnsureDatabaseExistsAsync(projectId, databaseId);
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        return (await LoadDraftLayoutAsync(databaseId, userId))
               ?? await LoadPublishedLayoutAsync(databaseId);
    }

    public async Task<List<TableSchemaForPromptDto>> GetSchemaForPromptAsync(long projectId, long databaseId, Guid userId)
    {
        await EnsureDatabaseExistsAsync(projectId, databaseId);
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        var published = await _databaseService.GetSchemaAsync(projectId, databaseId, userId);
        var forkSchema = await ApplyForkChangesAsync(databaseId, userId, published);
        return ToPromptSchema(forkSchema);
    }

    public async Task<SchemaChangeResDto?> UpdateDraftTableAsync(
        long projectId,
        long databaseId,
        Guid userId,
        long tableId,
        UpdateDraftTableReqDto req)
    {
        if (req.Description == null && req.DisplayName == null)
        {
            return null;
        }

        SchemaChangeResDto? result = null;
        if (req.Description != null)
        {
            result = await AddDraftChangeInternalAsync(
                projectId,
                databaseId,
                userId,
                SchemaChangeTargetType.Table,
                tableId,
                null,
                SchemaChangeProperty.Description,
                req.Description,
                null,
                allowClearReference: false);
        }

        if (req.DisplayName != null)
        {
            result = await AddDraftChangeInternalAsync(
                projectId,
                databaseId,
                userId,
                SchemaChangeTargetType.Table,
                tableId,
                null,
                SchemaChangeProperty.DisplayName,
                req.DisplayName,
                null,
                allowClearReference: false);
        }

        return result;
    }

    public async Task<SchemaChangeResDto?> UpdateDraftColumnAsync(
        long projectId,
        long databaseId,
        Guid userId,
        long tableId,
        long columnId,
        UpdateDraftColumnReqDto req)
    {
        if (req.Description == null && req.DisplayName == null)
        {
            return null;
        }

        SchemaChangeResDto? result = null;
        if (req.Description != null)
        {
            result = await AddDraftChangeInternalAsync(
                projectId,
                databaseId,
                userId,
                SchemaChangeTargetType.Column,
                tableId,
                columnId,
                SchemaChangeProperty.Description,
                req.Description,
                null,
                allowClearReference: false);
        }

        if (req.DisplayName != null)
        {
            result = await AddDraftChangeInternalAsync(
                projectId,
                databaseId,
                userId,
                SchemaChangeTargetType.Column,
                tableId,
                columnId,
                SchemaChangeProperty.DisplayName,
                req.DisplayName,
                null,
                allowClearReference: false);
        }

        return result;
    }

    public Task<SchemaChangeResDto> AddDraftColumnReferenceAsync(
        long projectId,
        long databaseId,
        Guid userId,
        long tableId,
        long columnId,
        AddColumnReferenceReqDto req)
    {
        var reference = new ReferenceChangeDto
        {
            ReferenceTableId = req.ReferenceTableId,
            ReferenceColumnId = req.ReferenceColumnId
        };

        return AddDraftChangeInternalAsync(
            projectId,
            databaseId,
            userId,
            SchemaChangeTargetType.Column,
            tableId,
            columnId,
            SchemaChangeProperty.Reference,
            null,
            reference,
            allowClearReference: false);
    }

    public Task<SchemaChangeResDto> RemoveDraftColumnReferenceAsync(
        long projectId,
        long databaseId,
        Guid userId,
        long tableId,
        long columnId)
    {
        return AddDraftChangeInternalAsync(
            projectId,
            databaseId,
            userId,
            SchemaChangeTargetType.Column,
            tableId,
            columnId,
            SchemaChangeProperty.Reference,
            null,
            null,
            allowClearReference: true);
    }

    private async Task<SchemaChangeResDto> AddDraftChangeInternalAsync(
        long projectId,
        long databaseId,
        Guid userId,
        SchemaChangeTargetType targetType,
        long tableId,
        long? columnId,
        SchemaChangeProperty property,
        string? newValue,
        ReferenceChangeDto? reference,
        bool allowClearReference)
    {
        await EnsureDatabaseExistsAsync(projectId, databaseId);
        await _accessGuard.EnsureProjectAccess(projectId, userId);
        ValidateChangeRequest(targetType, columnId, property);

        var published = await _databaseService.GetSchemaAsync(projectId, databaseId, userId);
        var forkSchema = await ApplyForkChangesAsync(databaseId, userId, published);
        var targetTable = published.FirstOrDefault(t => t.Id == tableId);
        if (targetTable == null)
        {
            throw new CustomException(ErrorCode.CustomText, "Table not found.");
        }

        var targetColumnName = (string?)null;
        if (targetType == SchemaChangeTargetType.Column)
        {
            var targetColumn = targetTable.Columns.FirstOrDefault(c => c.Id == columnId);
            if (targetColumn == null)
            {
                throw new CustomException(ErrorCode.CustomText, "Column not found.");
            }

            targetColumnName = targetColumn.Name;
        }

        if (property == SchemaChangeProperty.Reference)
        {
            ValidateReference(published, reference, allowClearReference);
        }

        var draftSchema = SchemaDraftApplier.Apply(forkSchema, await LoadDraftChangesAsync(databaseId, userId));
        var oldValueJson = GetCurrentValueJson(draftSchema, targetType, tableId, columnId, property);
        var newValueJson = GetNewValueJson(property, newValue, reference);
        var baseVersionNumber = await GetCurrentGlobalVersionNumberAsync(databaseId);

        var change = new SchemaChange
        {
            DatabaseId = databaseId,
            UserId = userId,
            Scope = SchemaChangeScope.Draft,
            TargetType = targetType,
            TargetKey = BuildTargetKey(tableId, columnId),
            TableName = targetTable.Name,
            ColumnName = targetColumnName,
            Property = property,
            OldValueJson = oldValueJson,
            NewValueJson = newValueJson,
            IsPublished = false,
            IsCanceled = false,
            BasePublishedVersionNumber = baseVersionNumber,
            CreatedAtUtc = DateTime.UtcNow
        };

        _db.SchemaChanges.Add(change);
        await _db.SaveChangesAsync();

        return ToDto(change);
    }

    public async Task RestoreDraftToChangeAsync(long projectId, long databaseId, Guid userId, long targetChangeId)
    {
        await EnsureDatabaseExistsAsync(projectId, databaseId);
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        var target = await _db.SchemaChanges
            .FirstOrDefaultAsync(c =>
                c.Id == targetChangeId &&
                c.DatabaseId == databaseId &&
                c.UserId == userId &&
                (c.Scope == SchemaChangeScope.Draft || c.Scope == null) &&
                !c.IsPublished &&
                !c.IsCanceled);

        if (target == null)
        {
            throw new CustomException(ErrorCode.CustomText, "Draft change not found.");
        }

        var laterChanges = await _db.SchemaChanges
            .Where(c =>
                c.DatabaseId == databaseId &&
                c.UserId == userId &&
                (c.Scope == SchemaChangeScope.Draft || c.Scope == null) &&
                !c.IsPublished &&
                !c.IsCanceled &&
                c.CreatedAtUtc > target.CreatedAtUtc)
            .ToListAsync();

        foreach (var change in laterChanges)
        {
            change.IsCanceled = true;
        }

        await _db.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<DraftChangeItemResDto>> GetDraftChangesAsync(
        long projectId,
        long databaseId,
        Guid userId,
        int limit,
        int offset,
        string order,
        DateTime? from,
        DateTime? to)
    {
        await EnsureDatabaseExistsAsync(projectId, databaseId);
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        var normalizedLimit = ClampLimit(limit);
        var normalizedOffset = Math.Max(0, offset);
        var normalizedOrder = NormalizeOrder(order);

        var query = _db.SchemaChanges
            .AsNoTracking()
            .Where(c => c.DatabaseId == databaseId
                        && c.UserId == userId
                        && (c.Scope == SchemaChangeScope.Draft || c.Scope == null)
                        && !c.IsPublished
                        && !c.IsCanceled);

        if (from.HasValue)
        {
            query = query.Where(c => c.CreatedAtUtc >= from.Value);
        }

        if (to.HasValue)
        {
            query = query.Where(c => c.CreatedAtUtc <= to.Value);
        }

        query = normalizedOrder == "asc"
            ? query.OrderBy(c => c.CreatedAtUtc).ThenBy(c => c.Id)
            : query.OrderByDescending(c => c.CreatedAtUtc).ThenByDescending(c => c.Id);

        var items = await query
            .Skip(normalizedOffset)
            .Take(normalizedLimit)
            .ToListAsync();

        return items.Select(ToDraftChangeItem).ToList();
    }

    public async Task<SchemaPublishedVersionResDto> PublishAsync(
        long projectId,
        long databaseId,
        Guid userId,
        PublishSchemaReqDto req)
    {
        await EnsureDatabaseExistsAsync(projectId, databaseId);
        await _accessGuard.EnsureProjectOwner(projectId, userId);

        var draftChanges = await LoadDraftChangesAsync(databaseId, userId);
        if (draftChanges.Count == 0)
        {
            throw new CustomException(ErrorCode.CustomText, "No draft changes to publish.");
        }

        var db = await LoadDatabaseWithSchemaAsync(projectId, databaseId);

        await using var transaction = await _db.Database.BeginTransactionAsync();

        var nextVersionNumber = await GetNextVersionNumberAsync(databaseId);

        foreach (var change in draftChanges)
        {
            ApplyChangeToEntities(change, db);
            change.IsPublished = true;
            change.PublishedVersionNumber = nextVersionNumber;
        }

        var version = new SchemaPublishedVersion
        {
            DatabaseId = databaseId,
            VersionNumber = nextVersionNumber,
            PublishedByUserId = userId,
            PublishedAtUtc = DateTime.UtcNow,
            Comment = req.Comment
        };

        _db.SchemaPublishedVersions.Add(version);

        var checkpoints = BuildCheckpoints(db, nextVersionNumber);
        _db.SchemaEntityCheckpoints.AddRange(checkpoints);

        await _db.SaveChangesAsync();
        await transaction.CommitAsync();

        return ToDto(version);
    }

    public async Task<IReadOnlyList<SchemaPublishedVersionResDto>> GetVersionsAsync(
        long projectId,
        long databaseId,
        Guid userId)
    {
        await EnsureDatabaseExistsAsync(projectId, databaseId);
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        var versions = await _db.SchemaPublishedVersions
            .Where(v => v.DatabaseId == databaseId)
            .OrderByDescending(v => v.VersionNumber)
            .ToListAsync();

        return versions.Select(ToDto).ToList();
    }

    public async Task RestorePublishedVersionAsync(
        long projectId,
        long databaseId,
        Guid userId,
        int versionNumber,
        string? comment)
    {
        await EnsureDatabaseExistsAsync(projectId, databaseId);
        await _accessGuard.EnsureProjectOwner(projectId, userId);

        var targetVersionExists = await _db.SchemaPublishedVersions
            .AnyAsync(v => v.DatabaseId == databaseId && v.VersionNumber == versionNumber);

        if (!targetVersionExists)
        {
            throw new CustomException(ErrorCode.CustomText, "Published version not found.");
        }

        var db = await LoadDatabaseWithSchemaAsync(projectId, databaseId);

        await using var transaction = await _db.Database.BeginTransactionAsync();

        foreach (var table in db.Tables)
        {
            table.DisplayName = null;
            table.Description = null;
            foreach (var column in table.Columns)
            {
                column.DisplayName = null;
                column.Description = null;
                column.ReferenceTableId = null;
                column.ReferenceColumnId = null;
                column.IsForeignKey = false;
            }
        }

        var checkpoints = await _db.SchemaEntityCheckpoints
            .Where(c => c.DatabaseId == databaseId && c.VersionNumber == versionNumber)
            .ToListAsync();

        ApplyCheckpoints(db, checkpoints);

        var nextVersionNumber = await GetNextVersionNumberAsync(databaseId);

        var version = new SchemaPublishedVersion
        {
            DatabaseId = databaseId,
            VersionNumber = nextVersionNumber,
            PublishedByUserId = userId,
            PublishedAtUtc = DateTime.UtcNow,
            Comment = $"Restore to v{versionNumber}: {comment}".Trim()
        };

        _db.SchemaPublishedVersions.Add(version);

        var newCheckpoints = BuildCheckpoints(db, nextVersionNumber);
        _db.SchemaEntityCheckpoints.AddRange(newCheckpoints);

        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    private async Task EnsureDatabaseExistsAsync(long projectId, long databaseId)
    {
        var exists = await _db.Databases.AnyAsync(d => d.Id == databaseId && d.ProjectId == projectId);
        if (!exists)
        {
            throw new CustomException(ErrorCode.DatabaseNotFound);
        }
    }

    private async Task<List<SchemaChange>> LoadDraftChangesAsync(long databaseId, Guid userId)
    {
        return await _db.SchemaChanges
            .Where(c => c.DatabaseId == databaseId
                        && c.UserId == userId
                        && (c.Scope == SchemaChangeScope.Draft || c.Scope == null)
                        && !c.IsPublished
                        && !c.IsCanceled)
            .OrderBy(c => c.CreatedAtUtc)
            .ToListAsync();
    }

    private async Task<SchemaFork?> LoadForkAsync(long databaseId, Guid userId)
    {
        return await _db.SchemaForks
            .FirstOrDefaultAsync(f => f.DatabaseId == databaseId && f.UserId == userId);
    }

    private async Task<List<SchemaChange>> LoadForkChangesAsync(long databaseId, long forkId, Guid userId)
    {
        return await _db.SchemaChanges
            .Where(c => c.DatabaseId == databaseId
                        && c.UserId == userId
                        && c.Scope == SchemaChangeScope.Fork
                        && c.ForkId == forkId
                        && !c.IsPublished
                        && !c.IsCanceled)
            .OrderBy(c => c.CreatedAtUtc)
            .ToListAsync();
    }

    private async Task<IReadOnlyList<TableSchemaDto>> ApplyForkChangesAsync(
        long databaseId,
        Guid userId,
        IReadOnlyList<TableSchemaDto> published)
    {
        var fork = await LoadForkAsync(databaseId, userId);
        if (fork == null)
        {
            return published;
        }

        var changes = await LoadForkChangesAsync(databaseId, fork.Id, userId);
        return SchemaDraftApplier.Apply(published, changes);
    }

    private async Task<Database> LoadDatabaseWithSchemaAsync(long projectId, long databaseId)
    {
        return await _db.Databases
            .Include(d => d.Tables)
            .ThenInclude(t => t.Columns)
            .FirstOrDefaultAsync(d => d.Id == databaseId && d.ProjectId == projectId)
               ?? throw new CustomException(ErrorCode.DatabaseNotFound);
    }

    private static void ValidateChangeRequest(
        SchemaChangeTargetType targetType,
        long? columnId,
        SchemaChangeProperty property)
    {
        if (targetType == SchemaChangeTargetType.Table && columnId.HasValue)
        {
            throw new CustomException(ErrorCode.CustomText, "ColumnId is not allowed for table changes.");
        }

        if (targetType == SchemaChangeTargetType.Column && !columnId.HasValue)
        {
            throw new CustomException(ErrorCode.CustomText, "ColumnId is required for column changes.");
        }

        if (property == SchemaChangeProperty.Reference && targetType != SchemaChangeTargetType.Column)
        {
            throw new CustomException(ErrorCode.CustomText, "Reference changes can only target columns.");
        }
    }

    private static void ValidateReference(
        IReadOnlyList<TableSchemaDto> published,
        ReferenceChangeDto? reference,
        bool allowClear)
    {
        if (reference == null)
        {
            if (allowClear)
            {
                return;
            }

            throw new CustomException(ErrorCode.CustomText, "Reference details are required.");
        }

        if (!reference.ReferenceTableId.HasValue && !reference.ReferenceColumnId.HasValue)
        {
            if (allowClear)
            {
                return;
            }

            throw new CustomException(ErrorCode.CustomText, "Reference table and column are required together.");
        }

        if (!reference.ReferenceTableId.HasValue || !reference.ReferenceColumnId.HasValue)
        {
            throw new CustomException(ErrorCode.CustomText, "Reference table and column are required together.");
        }

        var table = published.FirstOrDefault(t => t.Id == reference.ReferenceTableId.Value);
        if (table == null || table.Columns.All(c => c.Id != reference.ReferenceColumnId.Value))
        {
            throw new CustomException(ErrorCode.CustomText, "Reference target not found.");
        }
    }

    private static string BuildTargetKey(long tableId, long? columnId)
    {
        return columnId.HasValue
            ? $"table:{tableId}:column:{columnId.Value}"
            : $"table:{tableId}";
    }

    private static string? GetCurrentValueJson(
        IReadOnlyList<TableSchemaDto> draftSchema,
        SchemaChangeTargetType targetType,
        long tableId,
        long? columnId,
        SchemaChangeProperty property)
    {
        var table = draftSchema.First(t => t.Id == tableId);
        if (targetType == SchemaChangeTargetType.Table)
        {
            return property switch
            {
                SchemaChangeProperty.Description => JsonSerializer.Serialize(table.Description),
                SchemaChangeProperty.DisplayName => JsonSerializer.Serialize(table.DisplayName),
                _ => null
            };
        }

        var column = table.Columns.First(c => c.Id == columnId);
        return property switch
        {
            SchemaChangeProperty.Description => JsonSerializer.Serialize(column.Description),
            SchemaChangeProperty.DisplayName => JsonSerializer.Serialize(column.DisplayName),
            SchemaChangeProperty.Reference => JsonSerializer.Serialize(new ReferenceChangeDto
            {
                ReferenceTableId = column.ReferenceTableId,
                ReferenceColumnId = column.ReferenceColumnId
            }),
            _ => null
        };
    }

    private static string? GetNewValueJson(
        SchemaChangeProperty property,
        string? newValue,
        ReferenceChangeDto? reference)
    {
        return property switch
        {
            SchemaChangeProperty.Description => JsonSerializer.Serialize(newValue),
            SchemaChangeProperty.DisplayName => JsonSerializer.Serialize(newValue),
            SchemaChangeProperty.Reference => JsonSerializer.Serialize(reference),
            _ => null
        };
    }

    private static void ApplyChangeToEntities(SchemaChange change, Database db)
    {
        if (!TryGetTargetIds(change.TargetKey, out var tableId, out var columnId))
        {
            return;
        }

        var table = db.Tables.FirstOrDefault(t => t.Id == tableId);
        if (table == null)
        {
            return;
        }

        if (change.TargetType == SchemaChangeTargetType.Table)
        {
            switch (change.Property)
            {
                case SchemaChangeProperty.Description:
                    table.Description = DeserializeValue<string?>(change.NewValueJson);
                    break;
                case SchemaChangeProperty.DisplayName:
                    table.DisplayName = DeserializeValue<string?>(change.NewValueJson);
                    break;
            }

            return;
        }

        if (!columnId.HasValue)
        {
            return;
        }

        var column = table.Columns.FirstOrDefault(c => c.Id == columnId.Value);
        if (column == null)
        {
            return;
        }

        switch (change.Property)
        {
            case SchemaChangeProperty.Description:
                column.Description = DeserializeValue<string?>(change.NewValueJson);
                break;
            case SchemaChangeProperty.DisplayName:
                column.DisplayName = DeserializeValue<string?>(change.NewValueJson);
                break;
            case SchemaChangeProperty.Reference:
                var reference = DeserializeValue<ReferenceChangeDto>(change.NewValueJson);
                column.ReferenceTableId = ToNullableInt(reference?.ReferenceTableId);
                column.ReferenceColumnId = ToNullableInt(reference?.ReferenceColumnId);
                column.IsForeignKey = column.ReferenceTableId.HasValue && column.ReferenceColumnId.HasValue;
                break;
        }
    }

    private static List<SchemaEntityCheckpoint> BuildCheckpoints(Database db, int versionNumber)
    {
        var checkpoints = new List<SchemaEntityCheckpoint>();

        foreach (var table in db.Tables)
        {
            checkpoints.Add(new SchemaEntityCheckpoint
            {
                DatabaseId = db.Id,
                VersionNumber = versionNumber,
                EntityType = nameof(Table),
                EntityId = table.Id,
                Field = nameof(Table.DisplayName),
                ValueJson = JsonSerializer.Serialize(table.DisplayName)
            });
            checkpoints.Add(new SchemaEntityCheckpoint
            {
                DatabaseId = db.Id,
                VersionNumber = versionNumber,
                EntityType = nameof(Table),
                EntityId = table.Id,
                Field = nameof(Table.Description),
                ValueJson = JsonSerializer.Serialize(table.Description)
            });

            foreach (var column in table.Columns)
            {
                checkpoints.Add(new SchemaEntityCheckpoint
                {
                    DatabaseId = db.Id,
                    VersionNumber = versionNumber,
                    EntityType = nameof(Column),
                    EntityId = column.Id,
                    Field = nameof(Column.DisplayName),
                    ValueJson = JsonSerializer.Serialize(column.DisplayName)
                });
                checkpoints.Add(new SchemaEntityCheckpoint
                {
                    DatabaseId = db.Id,
                    VersionNumber = versionNumber,
                    EntityType = nameof(Column),
                    EntityId = column.Id,
                    Field = nameof(Column.Description),
                    ValueJson = JsonSerializer.Serialize(column.Description)
                });
                checkpoints.Add(new SchemaEntityCheckpoint
                {
                    DatabaseId = db.Id,
                    VersionNumber = versionNumber,
                    EntityType = nameof(Column),
                    EntityId = column.Id,
                    Field = nameof(Column.ReferenceTableId),
                    ValueJson = JsonSerializer.Serialize(column.ReferenceTableId)
                });
                checkpoints.Add(new SchemaEntityCheckpoint
                {
                    DatabaseId = db.Id,
                    VersionNumber = versionNumber,
                    EntityType = nameof(Column),
                    EntityId = column.Id,
                    Field = nameof(Column.ReferenceColumnId),
                    ValueJson = JsonSerializer.Serialize(column.ReferenceColumnId)
                });
            }
        }

        return checkpoints;
    }

    private static void ApplyCheckpoints(Database db, IEnumerable<SchemaEntityCheckpoint> checkpoints)
    {
        foreach (var checkpoint in checkpoints)
        {
            if (checkpoint.EntityType == nameof(Table))
            {
                var table = db.Tables.FirstOrDefault(t => t.Id == checkpoint.EntityId);
                if (table == null)
                {
                    continue;
                }

                if (checkpoint.Field == nameof(Table.Description))
                {
                    table.Description = DeserializeValue<string?>(checkpoint.ValueJson);
                }
                else if (checkpoint.Field == nameof(Table.DisplayName))
                {
                    table.DisplayName = DeserializeValue<string?>(checkpoint.ValueJson);
                }

                continue;
            }

            if (checkpoint.EntityType != nameof(Column))
            {
                continue;
            }

            var column = db.Tables.SelectMany(t => t.Columns).FirstOrDefault(c => c.Id == checkpoint.EntityId);
            if (column == null)
            {
                continue;
            }

            switch (checkpoint.Field)
            {
                case nameof(Column.DisplayName):
                    column.DisplayName = DeserializeValue<string?>(checkpoint.ValueJson);
                    break;
                case nameof(Column.Description):
                    column.Description = DeserializeValue<string?>(checkpoint.ValueJson);
                    break;
                case nameof(Column.ReferenceTableId):
                    column.ReferenceTableId = DeserializeValue<int?>(checkpoint.ValueJson);
                    break;
                case nameof(Column.ReferenceColumnId):
                    column.ReferenceColumnId = DeserializeValue<int?>(checkpoint.ValueJson);
                    break;
            }

            column.IsForeignKey = column.ReferenceTableId.HasValue && column.ReferenceColumnId.HasValue;
        }
    }

    private static SchemaChangeResDto ToDto(SchemaChange change)
    {
        return new SchemaChangeResDto
        {
            Id = change.Id,
            DatabaseId = change.DatabaseId,
            UserId = change.UserId,
            Scope = change.Scope,
            ForkId = change.ForkId,
            BasePublishedVersionNumber = change.BasePublishedVersionNumber,
            TargetType = change.TargetType,
            TargetKey = change.TargetKey,
            Property = change.Property,
            OldValueJson = change.OldValueJson,
            NewValueJson = change.NewValueJson,
            IsPublished = change.IsPublished,
            PublishedVersionNumber = change.PublishedVersionNumber,
            IsCanceled = change.IsCanceled,
            CreatedAtUtc = change.CreatedAtUtc
        };
    }

    private static DraftChangeItemResDto ToDraftChangeItem(SchemaChange change)
    {
        long? tableId = null;
        long? columnId = null;
        if (TryGetTargetIds(change.TargetKey, out var parsedTableId, out var parsedColumnId))
        {
            tableId = parsedTableId;
            columnId = parsedColumnId;
        }

        var oldValue = change.Property == SchemaChangeProperty.Reference
            ? null
            : DeserializeValue<string?>(change.OldValueJson);
        var newValue = change.Property == SchemaChangeProperty.Reference
            ? null
            : DeserializeValue<string?>(change.NewValueJson);
        var reference = change.Property == SchemaChangeProperty.Reference
            ? DeserializeValue<ReferenceChangeDto>(change.NewValueJson)
              ?? DeserializeValue<ReferenceChangeDto>(change.OldValueJson)
            : null;

        return new DraftChangeItemResDto
        {
            Id = change.Id,
            CreatedAt = change.CreatedAtUtc,
            CreatedByUserId = change.UserId,
            TargetType = change.TargetType,
            TableId = tableId,
            ColumnId = columnId,
            TableName = change.TableName,
            ColumnName = change.ColumnName,
            Property = change.Property,
            OldValue = oldValue,
            NewValue = newValue,
            Reference = reference
        };
    }

    private static SchemaPublishedVersionResDto ToDto(SchemaPublishedVersion version)
    {
        return new SchemaPublishedVersionResDto
        {
            Id = version.Id,
            DatabaseId = version.DatabaseId,
            VersionNumber = version.VersionNumber,
            PublishedByUserId = version.PublishedByUserId,
            PublishedAtUtc = version.PublishedAtUtc,
            Comment = version.Comment
        };
    }

    private static T? DeserializeValue<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return default;
        }

        return JsonSerializer.Deserialize<T>(json);
    }

    private static bool TryGetTargetIds(string targetKey, out long tableId, out long? columnId)
    {
        tableId = 0;
        columnId = null;

        var parts = targetKey.Split(':', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || parts[0] != "table")
        {
            return false;
        }

        if (!long.TryParse(parts[1], out tableId))
        {
            return false;
        }

        if (parts.Length >= 4 && parts[2] == "column")
        {
            if (long.TryParse(parts[3], out var parsedColumnId))
            {
                columnId = parsedColumnId;
            }
        }

        return true;
    }

    private static int? ToNullableInt(long? value)
    {
        if (!value.HasValue)
        {
            return null;
        }

        if (value.Value > int.MaxValue || value.Value < int.MinValue)
        {
            throw new CustomException(ErrorCode.CustomText, "Reference id out of range.");
        }

        return (int)value.Value;
    }

    private async Task<int> GetNextVersionNumberAsync(long databaseId)
    {
        var maxVersion = await _db.SchemaPublishedVersions
            .Where(v => v.DatabaseId == databaseId)
            .Select(v => (int?)v.VersionNumber)
            .MaxAsync();

        return (maxVersion ?? 0) + 1;
    }

    private async Task<int> GetCurrentGlobalVersionNumberAsync(long databaseId)
    {
        var maxVersion = await _db.SchemaPublishedVersions
            .Where(v => v.DatabaseId == databaseId)
            .Select(v => (int?)v.VersionNumber)
            .MaxAsync();

        return maxVersion ?? 0;
    }

    private static string NormalizeMode(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode))
        {
            return "global";
        }

        var normalized = mode.Trim().ToLowerInvariant();
        return normalized switch
        {
            "draft" => "draft",
            "fork" => "fork",
            _ => "global"
        };
    }

    private static string NormalizeOrder(string? order)
    {
        if (string.IsNullOrWhiteSpace(order))
        {
            return "desc";
        }

        var normalized = order.Trim().ToLowerInvariant();
        return normalized == "asc" ? "asc" : "desc";
    }

    private static int ClampLimit(int limit)
    {
        return Math.Clamp(limit, 1, 200);
    }

    private static IReadOnlyList<TableSchemaDto> ApplyLayoutToSchema(
        IReadOnlyList<TableSchemaDto> schema,
        LayoutDto layout)
    {
        var map = layout.Nodes.ToDictionary(n => n.TableId, n => n);
        foreach (var table in schema)
        {
            if (map.TryGetValue(table.Id, out var node))
            {
                table.Ui = new TableUiDto
                {
                    X = node.X,
                    Y = node.Y,
                    Width = node.Width,
                    Height = node.Height
                };
            }
        }

        return schema;
    }

    private async Task<LayoutDto> LoadPublishedLayoutAsync(long databaseId)
    {
        var layout = await _db.SchemaLayoutPublished
            .FirstOrDefaultAsync(l => l.DatabaseId == databaseId);

        if (layout == null)
        {
            return CreateDefaultLayout();
        }

        return new LayoutDto
        {
            Viewport = DeserializeValue<ViewportDto>(layout.ViewportJson) ?? new ViewportDto { X = 0, Y = 0, Zoom = 1 },
            Nodes = DeserializeValue<List<NodePosDto>>(layout.NodesJson) ?? new List<NodePosDto>()
        };
    }

    private async Task<LayoutDto?> LoadDraftLayoutAsync(long databaseId, Guid userId)
    {
        var layout = await _db.SchemaLayoutDrafts
            .FirstOrDefaultAsync(l => l.DatabaseId == databaseId && l.UserId == userId);

        if (layout == null)
        {
            return null;
        }

        return new LayoutDto
        {
            Viewport = DeserializeValue<ViewportDto>(layout.ViewportJson) ?? new ViewportDto { X = 0, Y = 0, Zoom = 1 },
            Nodes = DeserializeValue<List<NodePosDto>>(layout.NodesJson) ?? new List<NodePosDto>()
        };
    }

    private static LayoutDto CreateDefaultLayout()
    {
        return new LayoutDto
        {
            Viewport = new ViewportDto { X = 0, Y = 0, Zoom = 1 },
            Nodes = new List<NodePosDto>()
        };
    }

    private static List<TableSchemaForPromptDto> ToPromptSchema(IReadOnlyList<TableSchemaDto> schema)
    {
        return schema.Select(t => new TableSchemaForPromptDto
            {
                Id = t.Id,
                Name = t.Name,
                DisplayName = t.DisplayName,
                Description = t.Description,
                Columns = t.Columns.Select(c =>
                {
                    var refTable = schema.FirstOrDefault(rt => rt.Id == c.ReferenceTableId);
                    var refColumn = refTable?.Columns.FirstOrDefault(rc => rc.Id == c.ReferenceColumnId);

                      return new ColumnSchemaForPromptDto
                      {
                          Id = c.Id,
                          Name = c.Name,
                          DisplayName = c.DisplayName,
                          Type = c.Type,
                          Description = c.Description,
                          IsPrimaryKey = c.IsPrimaryKey,
                          IsForeignKey = c.IsForeignKey,
                        ReferenceTableName = refTable?.Name,
                        ReferenceColumnName = refColumn?.Name
                    };
                }).ToList()
            })
            .ToList();
    }
}
