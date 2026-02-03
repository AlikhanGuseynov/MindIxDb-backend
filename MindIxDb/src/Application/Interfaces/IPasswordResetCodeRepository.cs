public interface IPasswordResetCodeRepository
{
    Task CreateAsync(PasswordResetCode code);
    Task<PasswordResetCode?> GetByUserAndCodeHashAsync(Guid userId, string codeHash);
    Task<PasswordResetCode?> GetLatestActiveByUserAsync(Guid userId, DateTime now);
    Task UpdateAsync(PasswordResetCode code);
    Task InvalidateActiveByUserAsync(Guid userId, DateTime now);
}
