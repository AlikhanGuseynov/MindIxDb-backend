using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MindIxDb.Shared.Errors;

public class ResendEmailSender : IEmailSender
{
    private readonly HttpClient _httpClient;
    private readonly ResendOptions _options;
    private readonly ILogger<ResendEmailSender> _logger;

    public ResendEmailSender(HttpClient httpClient, IOptions<ResendOptions> options, ILogger<ResendEmailSender> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    public async Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        if (!_options.Enabled)
        {
            throw new CustomException(ErrorCode.CustomText, "Email sending is disabled.");
        }

        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            throw new CustomException(ErrorCode.CustomText, "Resend API key is not configured.");
        }

        message.Validate();

        var fromEmail = string.IsNullOrWhiteSpace(message.From) ? _options.FromEmail : message.From;
        if (string.IsNullOrWhiteSpace(fromEmail))
        {
            throw new ValidationException("From email is required.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "emails");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        request.Content = JsonContent.Create(new
        {
            from = fromEmail,
            to = new[] { message.To },
            subject = message.Subject,
            html = message.HtmlBody,
            text = message.TextBody
        });

        _logger.LogInformation("Sending email via Resend to {Email}", message.To);
        using var response = await _httpClient.SendAsync(request, ct);

        if (!response.IsSuccessStatusCode)
        {
            var responseBody = await response.Content.ReadAsStringAsync(ct);
            var errorMessage = TryGetErrorMessage(responseBody);
            _logger.LogWarning(
                "Resend email failed with status {StatusCode}. Response: {Response}",
                response.StatusCode,
                string.IsNullOrWhiteSpace(responseBody) ? "<empty>" : responseBody);

            var messageText = string.IsNullOrWhiteSpace(errorMessage)
                ? "Resend email request failed."
                : $"Resend email request failed: {errorMessage}";
            throw new CustomException(ErrorCode.CustomText, messageText);
        }
    }

    private static string? TryGetErrorMessage(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(responseBody);
            if (doc.RootElement.TryGetProperty("message", out var message))
            {
                return message.GetString();
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }
}
