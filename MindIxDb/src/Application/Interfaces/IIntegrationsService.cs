public interface IIntegrationsService
{
    Task<StartIntegrationConnectResDto> StartTelegramConnectAsync(long projectId, Guid userId);
    Task<IReadOnlyList<IntegrationConnectionResDto>> GetConnectionsAsync(long projectId, Guid userId);
    Task<IReadOnlyList<IntegrationConnectionWithContextResDto>> GetAllUserConnectionsAsync(Guid userId);
    Task<IntegrationConnectionResDto> RenameConnectionAsync(long projectId, Guid userId, long connectionId, string name);
    Task<IntegrationConnectionResDto> ToggleConnectionAsync(long projectId, Guid userId, long connectionId, bool isEnabled);
    Task DisconnectAsync(long projectId, Guid userId, long connectionId);
    Task<IntegrationConnectionResDto> TestConnectionAsync(long projectId, Guid userId, long connectionId, CancellationToken ct = default);
}
