using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MindixDb.Application.DTOs;

[ApiController]
[Route("api/chat")]
[Authorize]
public class ChatsController : ControllerBase
{
    private readonly IChatService _chatService;
    private readonly IHashIdEncoder _hashId;
    private readonly IMessageService _messageService;
    private readonly IUserService _userService;

    public ChatsController(
        IChatService chatService,
        IUserService userService,
        IHashIdEncoder hashId,
        IMessageService messageService
    )
    {
        _chatService = chatService;
        _userService = userService;
        _hashId = hashId;
        _messageService = messageService;
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateChatReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var result = await _chatService.CreateAsync(userId, dto);
        return Ok(new { chatId = result });
    }

    [HttpGet("{chatId}/messages")]
    public async Task<IActionResult> GetMessages(string chatId, [FromQuery] int page = 1, [FromQuery] int limit = 20)
    {
        var userId = _userService.GetCurrentUserId();
        var longId = _hashId.Decode(chatId);
        var result = await _messageService.GetMessagesByChatIdAsync(longId, userId, page, limit);
        return Ok(result);
    }

    [HttpGet("{chatId}")]
    public async Task<IActionResult> GetChat(string chatId)
    {
        var userId = _userService.GetCurrentUserId();
        var decodedChatId = _hashId.Decode(chatId);
        var result = await _chatService.GetByIdAsync(decodedChatId, userId);
        return Ok(result);
    }

    [HttpGet("my")]
    public async Task<IActionResult> GetMyChats([FromQuery] int page = 1, [FromQuery] int limit = 20)
    {
        var userId = _userService.GetCurrentUserId();
        var result = await _chatService.GetAllForUserAsync(userId, page, limit);
        return Ok(result);
    }

    [HttpGet("by-organization/{orgId}")]
    public async Task<IActionResult> GetByOrganization(
        string orgId,
        [FromQuery] int page = 1,
        [FromQuery] int limit = 20,
        [FromQuery] string? projectId = null,
        [FromQuery] string? databaseId = null)
    {
        var userId = _userService.GetCurrentUserId();
        var organizationId = _hashId.Decode(orgId);
        var decodedProjectId = string.IsNullOrWhiteSpace(projectId) ? (long?)null : _hashId.Decode(projectId);
        var decodedDatabaseId = string.IsNullOrWhiteSpace(databaseId) ? (long?)null : _hashId.Decode(databaseId);
        var result = await _chatService.GetByOrganizationForUserAsync(
            organizationId,
            userId,
            page,
            limit,
            decodedProjectId,
            decodedDatabaseId);
        return Ok(result);
    }

    [HttpPost("{chatId}/messages")]
    public async Task<IActionResult> CreateMessage(string chatId, [FromBody] CreateMessageReqDto dto)
    {
        var userId = _userService.GetCurrentUserId();
        var decodedChatId = _hashId.Decode(chatId);
        var message = await _messageService.CreateMessageAsync(decodedChatId, userId, dto);
        return Ok(message);
    }
}
