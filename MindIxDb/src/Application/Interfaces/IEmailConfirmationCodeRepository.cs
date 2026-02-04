public interface IEmailConfirmationCodeRepository
{
    Task CreateAsync(EmailConfirmationCode code);
    Task<EmailConfirmationCode?> GetByUserAndCodeHashAsync(Guid userId, string codeHash);
    Task<EmailConfirmationCode?> GetLatestActiveByUserAsync(Guid userId, DateTime now);
    Task UpdateAsync(EmailConfirmationCode code);
    Task InvalidateActiveByUserAsync(Guid userId, DateTime now);
}
