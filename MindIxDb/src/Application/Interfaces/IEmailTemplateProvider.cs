public interface IEmailTemplateProvider
{
    Task<string> GetTemplateAsync(string templateName, CancellationToken ct = default);
}
