using Microsoft.Extensions.Logging;
using MindIxDb.Shared.Errors;

public class FileEmailTemplateProvider : IEmailTemplateProvider
{
    private const string TemplateDirectory = "EmailTemplates";
    private readonly ILogger<FileEmailTemplateProvider> _logger;

    public FileEmailTemplateProvider(ILogger<FileEmailTemplateProvider> logger)
    {
        _logger = logger;
    }

    public async Task<string> GetTemplateAsync(string templateName, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(templateName))
        {
            throw new ValidationException("Template name is required.");
        }

        var path = Path.Combine(AppContext.BaseDirectory, TemplateDirectory, templateName);
        if (!File.Exists(path))
        {
            _logger.LogWarning("Email template not found at {Path}", path);
            throw new CustomException(ErrorCode.CustomText, $"Email template '{templateName}' not found.");
        }

        return await File.ReadAllTextAsync(path, ct);
    }
}
