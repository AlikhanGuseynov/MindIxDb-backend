using Microsoft.Extensions.Logging;

public class AuthEmailService
{
    private const string AuthTemplateName = "auth-otp.html";
    private const string EmailConfirmTemplateName = "email-confirm-otp.html";
    private const string PasswordResetTemplateName = "password-reset-otp.html";
    private readonly IEmailSender _emailSender;
    private readonly IEmailTemplateProvider _templateProvider;
    private readonly IEmailTemplateRenderer _templateRenderer;
    private readonly ILogger<AuthEmailService> _logger;

    public AuthEmailService(
        IEmailSender emailSender,
        IEmailTemplateProvider templateProvider,
        IEmailTemplateRenderer templateRenderer,
        ILogger<AuthEmailService> logger)
    {
        _emailSender = emailSender;
        _templateProvider = templateProvider;
        _templateRenderer = templateRenderer;
        _logger = logger;
    }

    public async Task SendOtpAsync(string toEmail, string otpCode, string magicLink, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(toEmail))
        {
            throw new ValidationException("Recipient email is required.");
        }

        if (string.IsNullOrWhiteSpace(otpCode))
        {
            throw new ValidationException("OTP code is required.");
        }

        if (string.IsNullOrWhiteSpace(magicLink))
        {
            throw new ValidationException("Magic link is required.");
        }

        var template = await _templateProvider.GetTemplateAsync(AuthTemplateName, ct);
        var html = _templateRenderer.Render(template, new Dictionary<string, string>
        {
            ["OTP_CODE"] = otpCode,
            ["MAGIC_LINK"] = magicLink
        });

        var textBody = $"Your verification code is {otpCode}. Use this link to continue: {magicLink}";
        var message = new EmailMessage(toEmail, "Your MindIxDb verification code", html, textBody);
        message.Validate();

        _logger.LogInformation("Sending auth email to {Email}", toEmail);
        await _emailSender.SendAsync(message, ct);
    }

    public async Task SendEmailConfirmationAsync(string toEmail, string otpCode, string magicLink, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(toEmail))
        {
            throw new ValidationException("Recipient email is required.");
        }

        if (string.IsNullOrWhiteSpace(otpCode))
        {
            throw new ValidationException("OTP code is required.");
        }

        if (string.IsNullOrWhiteSpace(magicLink))
        {
            throw new ValidationException("Magic link is required.");
        }

        var template = await _templateProvider.GetTemplateAsync(EmailConfirmTemplateName, ct);
        var html = _templateRenderer.Render(template, new Dictionary<string, string>
        {
            ["OTP_CODE"] = otpCode,
            ["MAGIC_LINK"] = magicLink
        });

        var textBody = $"Your email confirmation code is {otpCode}. Use this link to continue: {magicLink}";
        var message = new EmailMessage(toEmail, "Confirm your MindIxDb email", html, textBody);
        message.Validate();

        _logger.LogInformation("Sending email confirmation to {Email}", toEmail);
        await _emailSender.SendAsync(message, ct);
    }

    public async Task SendPasswordResetAsync(string toEmail, string otpCode, string magicLink, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(toEmail))
        {
            throw new ValidationException("Recipient email is required.");
        }

        if (string.IsNullOrWhiteSpace(otpCode))
        {
            throw new ValidationException("OTP code is required.");
        }

        if (string.IsNullOrWhiteSpace(magicLink))
        {
            throw new ValidationException("Magic link is required.");
        }

        var template = await _templateProvider.GetTemplateAsync(PasswordResetTemplateName, ct);
        var html = _templateRenderer.Render(template, new Dictionary<string, string>
        {
            ["OTP_CODE"] = otpCode,
            ["MAGIC_LINK"] = magicLink
        });

        var textBody = $"Your password reset code is {otpCode}. Use this link to continue: {magicLink}";
        var message = new EmailMessage(toEmail, "Reset your MindIxDb password", html, textBody);
        message.Validate();

        _logger.LogInformation("Sending password reset email to {Email}", toEmail);
        await _emailSender.SendAsync(message, ct);
    }
}
