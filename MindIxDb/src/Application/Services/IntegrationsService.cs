using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;

public class IntegrationsService : IIntegrationsService
{
    private const int CodeLength = 8;
    private static readonly char[] CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789".ToCharArray();
    private static readonly TimeSpan SessionTtl = TimeSpan.FromMinutes(10);
    private const int CodeGenerationAttempts = 5;
    private const int DisplayNameMaxLength = 200;

    private readonly AppDbContext _db;
    private readonly IAccessGuard _accessGuard;
    private readonly IHashIdEncoder _hash;
    private readonly ITelegramProviderClient _telegram;
    private readonly ITelegramConnectionBridge _bridge;
    private readonly IConfiguration _configuration;

    public IntegrationsService(
        AppDbContext db,
        IAccessGuard accessGuard,
        IHashIdEncoder hash,
        ITelegramProviderClient telegram,
        ITelegramConnectionBridge bridge,
        IConfiguration configuration)
    {
        _db = db;
        _accessGuard = accessGuard;
        _hash = hash;
        _telegram = telegram;
        _bridge = bridge;
        _configuration = configuration;
    }

    public async Task<StartIntegrationConnectResDto> StartTelegramConnectAsync(long projectId, Guid userId)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        var now = DateTime.UtcNow;
        var code = await GenerateUniqueCodeAsync(IntegrationProvider.Telegram, now);
        var session = new IntegrationConnectSession
        {
            ProjectId = projectId,
            CreatedByUserId = userId,
            Provider = IntegrationProvider.Telegram,
            Code = code,
            ExpiresAt = now.Add(SessionTtl),
            Status = IntegrationConnectSessionStatus.Created,
            CreatedAt = now
        };

        _db.IntegrationConnectSessions.Add(session);
        await _db.SaveChangesAsync();

        return new StartIntegrationConnectResDto
        {
            SessionId = _hash.Encode(session.Id),
            Code = code,
            ExpiresAt = session.ExpiresAt,
            BotUsername = _configuration["Integrations:Telegram:BotUsername"]
        };
    }

    public async Task<IReadOnlyList<IntegrationConnectionResDto>> GetConnectionsAsync(long projectId, Guid userId)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        var connections = await _db.IntegrationConnections
            .AsNoTracking()
            .Where(c => c.ProjectId == projectId && c.CreatedByUserId == userId)
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync();

        return connections.Select(MapConnection).ToList();
    }

    public async Task<IReadOnlyList<IntegrationConnectionWithContextResDto>> GetAllUserConnectionsAsync(Guid userId)
    {
        var userProjectIds = await _db.ProjectMembers
            .AsNoTracking()
            .Where(pm => pm.UserId == userId)
            .Select(pm => pm.ProjectId)
            .ToListAsync();

        var connections = await _db.IntegrationConnections
            .AsNoTracking()
            .Include(c => c.Project)
            .ThenInclude(p => p.Organization)
            .Where(c => userProjectIds.Contains(c.ProjectId) && c.CreatedByUserId == userId)
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync();

        return connections.Select(MapConnectionWithContext).ToList();
    }

    public async Task<IntegrationConnectionResDto> RenameConnectionAsync(
        long projectId,
        Guid userId,
        long connectionId,
        string name)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);
        if (string.IsNullOrWhiteSpace(name))
            throw new CustomException(ErrorCode.CustomText, "Display name is required.");
        if (name.Length > DisplayNameMaxLength)
            throw new CustomException(ErrorCode.CustomText, $"Display name exceeds {DisplayNameMaxLength} characters.");

        var connection = await GetConnectionAsync(projectId, userId, connectionId);
        connection.DisplayName = name.Trim();
        connection.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        if (connection.Provider == IntegrationProvider.Telegram)
            await _bridge.SyncFromIntegrationAsync(projectId, connection.Id);
        return MapConnection(connection);
    }

    public async Task<IntegrationConnectionResDto> ToggleConnectionAsync(
        long projectId,
        Guid userId,
        long connectionId,
        bool isEnabled)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);
        var connection = await GetConnectionAsync(projectId, userId, connectionId);
        connection.IsEnabled = isEnabled;
        connection.UpdatedAt = DateTime.UtcNow;

        if (!isEnabled)
        {
            connection.Status = IntegrationConnectionStatus.Disabled;
        }
        else if (connection.Status == IntegrationConnectionStatus.Disabled)
        {
            connection.Status = connection.LastError == null
                ? IntegrationConnectionStatus.Connected
                : IntegrationConnectionStatus.TestFailed;
        }

        await _db.SaveChangesAsync();
        if (connection.Provider == IntegrationProvider.Telegram)
            await _bridge.SyncFromIntegrationAsync(projectId, connection.Id);
        return MapConnection(connection);
    }

    public async Task DisconnectAsync(long projectId, Guid userId, long connectionId)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);
        var connection = await GetConnectionAsync(projectId, userId, connectionId);
        if (connection.Provider == IntegrationProvider.Telegram)
        {
            connection.IsEnabled = false;
            connection.Status = IntegrationConnectionStatus.Disabled;
            connection.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            await _bridge.SyncFromIntegrationAsync(projectId, connection.Id);
        }
        _db.IntegrationConnections.Remove(connection);
        await _db.SaveChangesAsync();
    }

    public async Task<IntegrationConnectionResDto> TestConnectionAsync(
        long projectId,
        Guid userId,
        long connectionId,
        CancellationToken ct = default)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);
        var connection = await GetConnectionAsync(projectId, userId, connectionId);

        var now = DateTime.UtcNow;
        connection.IsEnabled = true;
        connection.Status = IntegrationConnectionStatus.PendingTest;
        connection.UpdatedAt = now;
        await _db.SaveChangesAsync(ct);

        try
        {
            await _telegram.SendTestMessageAsync(connection.TargetId, ct);
            connection.Status = IntegrationConnectionStatus.Connected;
            connection.LastError = null;
            connection.LastTestedAt = now;
            connection.UpdatedAt = now;
            await _db.SaveChangesAsync(ct);
            if (connection.Provider == IntegrationProvider.Telegram)
                await _bridge.SyncFromIntegrationAsync(projectId, connection.Id, ct);
            return MapConnection(connection);
        }
        catch (CustomException ex)
        {
            connection.Status = IntegrationConnectionStatus.TestFailed;
            connection.LastError = ex.Message;
            connection.LastTestedAt = now;
            connection.UpdatedAt = now;
            await _db.SaveChangesAsync(ct);
            if (connection.Provider == IntegrationProvider.Telegram)
                await _bridge.SyncFromIntegrationAsync(projectId, connection.Id, ct);
            throw;
        }
    }

    private async Task<string> GenerateUniqueCodeAsync(IntegrationProvider provider, DateTime now)
    {
        for (var attempt = 0; attempt < CodeGenerationAttempts; attempt++)
        {
            var code = GenerateCode();
            var exists = await _db.IntegrationConnectSessions
                .AsNoTracking()
                .AnyAsync(s => s.Provider == provider
                               && s.Code == code
                               && s.Status == IntegrationConnectSessionStatus.Created
                               && s.ExpiresAt > now);

            if (!exists)
                return code;
        }

        throw new CustomException(ErrorCode.CustomText, "Failed to generate integration code.");
    }

    private static string GenerateCode()
    {
        Span<byte> buffer = stackalloc byte[CodeLength];
        RandomNumberGenerator.Fill(buffer);
        var chars = new char[CodeLength];
        for (var i = 0; i < CodeLength; i++)
            chars[i] = CodeAlphabet[buffer[i] % CodeAlphabet.Length];
        return new string(chars);
    }

    private async Task<IntegrationConnection> GetConnectionAsync(long projectId, Guid userId, long connectionId)
    {
        var connection = await _db.IntegrationConnections
            .FirstOrDefaultAsync(c => c.Id == connectionId
                                      && c.ProjectId == projectId
                                      && c.CreatedByUserId == userId);

        if (connection == null)
            throw new CustomException(ErrorCode.IntegrationConnectionNotFound);

        return connection;
    }

    private IntegrationConnectionResDto MapConnection(IntegrationConnection connection)
    {
        return new IntegrationConnectionResDto
        {
            Id = _hash.Encode(connection.Id),
            Provider = connection.Provider,
            DisplayName = connection.DisplayName,
            Status = connection.Status,
            IsEnabled = connection.IsEnabled,
            LastTestedAt = connection.LastTestedAt,
            LastError = connection.LastError,
            CreatedAt = connection.CreatedAt
        };
    }

    private IntegrationConnectionWithContextResDto MapConnectionWithContext(IntegrationConnection connection)
    {
        return new IntegrationConnectionWithContextResDto
        {
            Id = _hash.Encode(connection.Id),
            Provider = connection.Provider,
            DisplayName = connection.DisplayName,
            Status = connection.Status,
            IsEnabled = connection.IsEnabled,
            LastTestedAt = connection.LastTestedAt,
            LastError = connection.LastError,
            CreatedAt = connection.CreatedAt,
            ProjectId = _hash.Encode(connection.ProjectId),
            ProjectName = connection.Project.Name,
            OrganizationId = _hash.Encode(connection.Project.OrganizationId),
            OrganizationName = connection.Project.Organization.Name
        };
    }
}
