using Microsoft.AspNetCore.Mvc;

[Route("api/projects/{projectId}/databases")]
[ApiController]
public class ProjectDatabasesController : ControllerBase
{
    private readonly IHashIdEncoder _hash;
    private readonly IDatabaseService _service;
    private readonly ISchemaRevisionService _schemaRevisionService;
    private readonly IUserService _userService;

    public ProjectDatabasesController(
        IDatabaseService service,
        ISchemaRevisionService schemaRevisionService,
        IHashIdEncoder hash,
        IUserService userService)
    {
        _service = service;
        _schemaRevisionService = schemaRevisionService;
        _hash = hash;
        _userService = userService;
    }

    [HttpPost]
    public async Task<ActionResult<string>> Create(string projectId, CreateDatabaseReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var id = _hash.Decode(projectId);
        var project = await _service.CreateAsync(id, dto, userId);
        return Ok(project.Id);
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<DatabaseResDto>>> GetAll(string projectId)
    {
        var userId = _userService.GetCurrentUserId();
        var id = _hash.Decode(projectId);
        var result = await _service.GetAllAsync(id, userId);
        return Ok(result);
    }

    [HttpGet("{databaseId}")]
    public async Task<ActionResult<DatabaseResDto>> Get(string projectId, string databaseId)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var did = _hash.Decode(databaseId);
        var result = await _service.GetAsync(pid, did, userId);
        return Ok(result);
    }

    [HttpPut("{databaseId}")]
    public async Task<IActionResult> Update(string projectId, string databaseId, UpdateDatabaseReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var did = _hash.Decode(databaseId);
        await _service.UpdateAsync(pid, did, dto, userId);
        return NoContent();
    }

    [HttpDelete("{databaseId}")]
    public async Task<IActionResult> Delete(string projectId, string databaseId)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var did = _hash.Decode(databaseId);
        await _service.DeleteAsync(pid, did, userId);
        return NoContent();
    }

    [HttpPost("/api/projects/databases/test-connection")]
    public async Task<ActionResult<object>> TestConnection([FromBody] CreateDatabaseReqDto dto)
    {
        var success = await _service.TestConnectionAsync(dto);
        Console.WriteLine($"[TestConnection success] {success}");
        return Ok(new { success });
    }

    [HttpGet("{databaseId}/schema")]
    public async Task<ActionResult<List<TableSchemaDto>>> GetSchema(string projectId, string databaseId)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var did = _hash.Decode(databaseId);

        var schema = await _schemaRevisionService.GetPublishedSchemaAsync(pid, did, userId);
        return Ok(schema);
    }

    [HttpGet("{databaseId}/schema/draft")]
    public async Task<ActionResult<IReadOnlyList<TableSchemaDto>>> GetDraftSchema(string projectId, string databaseId)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var did = _hash.Decode(databaseId);

        var schema = await _schemaRevisionService.GetDraftSchemaAsync(pid, did, userId);
        return Ok(schema);
    }

    [HttpGet("{databaseId}/schema/state")]
    public async Task<ActionResult<SchemaStateResDto>> GetSchemaState(
        string projectId,
        string databaseId,
        [FromQuery] string? mode = null)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var did = _hash.Decode(databaseId);

        var state = await _schemaRevisionService.GetSchemaStateAsync(pid, did, userId, mode ?? "global");
        return Ok(state);
    }

    [HttpPatch("{databaseId}/schema/draft/tables/{tableId}")]
    public async Task<ActionResult<SchemaChangeResDto>> UpdateDraftTable(
        string projectId,
        string databaseId,
        long tableId,
        UpdateDraftTableReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var did = _hash.Decode(databaseId);

        var result = await _schemaRevisionService.UpdateDraftTableAsync(pid, did, userId, tableId, dto);
        if (result == null)
        {
            return NoContent();
        }

        return Ok(result);
    }

    [HttpPatch("{databaseId}/schema/draft/tables/{tableId}/columns/{columnId}")]
    public async Task<ActionResult<SchemaChangeResDto>> UpdateDraftColumn(
        string projectId,
        string databaseId,
        long tableId,
        long columnId,
        UpdateDraftColumnReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var did = _hash.Decode(databaseId);

        var result = await _schemaRevisionService.UpdateDraftColumnAsync(pid, did, userId, tableId, columnId, dto);
        if (result == null)
        {
            return NoContent();
        }

        return Ok(result);
    }

    [HttpPost("{databaseId}/schema/draft/tables/{tableId}/columns/{columnId}/reference")]
    public async Task<ActionResult<SchemaChangeResDto>> AddDraftColumnReference(
        string projectId,
        string databaseId,
        long tableId,
        long columnId,
        AddColumnReferenceReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var did = _hash.Decode(databaseId);

        var result = await _schemaRevisionService.AddDraftColumnReferenceAsync(pid, did, userId, tableId, columnId, dto);
        return Ok(result);
    }

    [HttpDelete("{databaseId}/schema/draft/tables/{tableId}/columns/{columnId}/reference")]
    public async Task<ActionResult<SchemaChangeResDto>> RemoveDraftColumnReference(
        string projectId,
        string databaseId,
        long tableId,
        long columnId)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var did = _hash.Decode(databaseId);

        var result = await _schemaRevisionService.RemoveDraftColumnReferenceAsync(pid, did, userId, tableId, columnId);
        return Ok(result);
    }

    [HttpPost("{databaseId}/schema/draft/restore")]
    public async Task<IActionResult> RestoreDraft(
        string projectId,
        string databaseId,
        RestoreDraftReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var did = _hash.Decode(databaseId);

        await _schemaRevisionService.RestoreDraftToChangeAsync(pid, did, userId, dto.TargetChangeId);
        return NoContent();
    }

    [HttpGet("{databaseId}/schema/draft/changes")]
    public async Task<ActionResult<IReadOnlyList<DraftChangeItemResDto>>> GetDraftChanges(
        string projectId,
        string databaseId,
        [FromQuery] int? limit = null,
        [FromQuery] int? offset = null,
        [FromQuery] string? order = null,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var did = _hash.Decode(databaseId);

        var result = await _schemaRevisionService.GetDraftChangesAsync(
            pid,
            did,
            userId,
            limit ?? 50,
            offset ?? 0,
            order ?? "desc",
            from,
            to);

        return Ok(result);
    }

    [HttpPost("{databaseId}/schema/publish")]
    public async Task<ActionResult<SchemaPublishedVersionResDto>> PublishSchema(
        string projectId,
        string databaseId,
        PublishSchemaReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var did = _hash.Decode(databaseId);

        var result = await _schemaRevisionService.PublishAsync(pid, did, userId, dto);
        return Ok(result);
    }

    [HttpGet("{databaseId}/schema/versions")]
    public async Task<ActionResult<IReadOnlyList<SchemaPublishedVersionResDto>>> GetSchemaVersions(
        string projectId,
        string databaseId)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var did = _hash.Decode(databaseId);

        var result = await _schemaRevisionService.GetVersionsAsync(pid, did, userId);
        return Ok(result);
    }

    [HttpPost("{databaseId}/schema/versions/{versionNumber}/restore")]
    public async Task<IActionResult> RestorePublishedVersion(
        string projectId,
        string databaseId,
        int versionNumber,
        RestorePublishedReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var did = _hash.Decode(databaseId);

        await _schemaRevisionService.RestorePublishedVersionAsync(pid, did, userId, versionNumber, dto.Comment);
        return NoContent();
    }

    [HttpPost("{databaseId}/schema/fork/save-from-draft")]
    public async Task<ActionResult<SchemaForkResDto>> SaveDraftToFork(
        string projectId,
        string databaseId,
        SaveDraftToForkReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var did = _hash.Decode(databaseId);

        var result = await _schemaRevisionService.SaveDraftToForkAsync(pid, did, userId, dto);
        return Ok(result);
    }

    [HttpPut("{databaseId}/schema/layout/draft")]
    public async Task<IActionResult> UpsertDraftLayout(
        string projectId,
        string databaseId,
        UpsertLayoutReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var did = _hash.Decode(databaseId);

        await _schemaRevisionService.UpsertDraftLayoutAsync(pid, did, userId, dto);
        return NoContent();
    }

    [HttpGet("{databaseId}/schema/layout")]
    public async Task<ActionResult<LayoutDto>> GetPublishedLayout(string projectId, string databaseId)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var did = _hash.Decode(databaseId);

        var layout = await _schemaRevisionService.GetPublishedLayoutAsync(pid, did, userId);
        return Ok(layout);
    }

    [HttpGet("{databaseId}/schema/layout/draft")]
    public async Task<ActionResult<LayoutDto>> GetDraftLayout(string projectId, string databaseId)
    {
        var userId = _userService.GetCurrentUserId();
        var pid = _hash.Decode(projectId);
        var did = _hash.Decode(databaseId);

        var layout = await _schemaRevisionService.GetDraftLayoutAsync(pid, did, userId);
        return Ok(layout);
    }
}
