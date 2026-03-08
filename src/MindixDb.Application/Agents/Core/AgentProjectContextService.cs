using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using mindixdb.Infrastructure.DbContexts;
using MindixDb.Application.Agents.Abstractions;
using MindixDb.Application.Agents.Core.Models;

namespace MindixDb.Application.Agents.Core;

public class AgentProjectContextService : IAgentProjectContextService
{
    private readonly AppDbContext _db;
    private readonly ILogger<AgentProjectContextService> _logger;

    public AgentProjectContextService(AppDbContext db, ILogger<AgentProjectContextService> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<AgentProjectContextResult> LoadAsync(long chatId, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Agent project context lookup started. ChatId: {ChatId}", chatId);

        var result = new AgentProjectContextResult { ChatId = chatId };

        var chat = await _db.Chats
            .AsNoTracking()
            .Include(c => c.Database)
                .ThenInclude(d => d.Tables)
                    .ThenInclude(t => t.Columns)
            .FirstOrDefaultAsync(c => c.Id == chatId, cancellationToken);

        if (chat is null)
        {
            var error = $"Chat '{chatId}' not found.";
            result.Errors.Add(error);
            _logger.LogWarning("Agent project context lookup failed: {Error}", error);
            return result;
        }

        result.ProjectId = chat.ProjectId;
        result.DatabaseId = chat.DatabaseId;
        result.ChatName = chat.Name;
        result.DatabaseType = chat.Database?.Type.ToString();

        if (chat.Database is null)
        {
            result.Errors.Add("Chat does not have an attached database.");
            _logger.LogWarning("Chat {ChatId} has no database attached.", chatId);
            return result;
        }

        result.AvailableTables = chat.Database.Tables
            .Select(table => new AgentTableInfo
            {
                Id = table.Id,
                Name = table.Name,
                DisplayName = table.DisplayName
            })
            .OrderBy(table => table.Name)
            .ToList();

        result.AvailableColumns = chat.Database.Tables
            .SelectMany(table => table.Columns.Select(column => new AgentColumnInfo
            {
                Id = column.Id,
                TableId = table.Id,
                TableName = table.Name,
                Name = column.Name,
                DisplayName = column.DisplayName,
                Type = column.Type
            }))
            .OrderBy(column => column.TableName)
            .ThenBy(column => column.Name)
            .ToList();

        _logger.LogInformation(
            "Agent project context resolved. ChatId: {ChatId}, ProjectId: {ProjectId}, DatabaseId: {DatabaseId}, Tables: {TableCount}, Columns: {ColumnCount}",
            chatId,
            result.ProjectId,
            result.DatabaseId,
            result.AvailableTables.Count,
            result.AvailableColumns.Count);

        return result;
    }
}
