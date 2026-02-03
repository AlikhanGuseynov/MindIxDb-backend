using System.ComponentModel.DataAnnotations;

public class EmailMessage
{
    public EmailMessage(string to, string subject, string htmlBody, string? textBody = null, string? from = null)
    {
        To = to;
        Subject = subject;
        HtmlBody = htmlBody;
        TextBody = textBody;
        From = from;
    }

    [Required]
    [EmailAddress]
    public string To { get; }

    [Required]
    public string Subject { get; }

    [Required]
    public string HtmlBody { get; }

    public string? TextBody { get; }

    public string? From { get; }

    public void Validate()
    {
        var context = new ValidationContext(this);
        var results = new List<ValidationResult>();
        if (!Validator.TryValidateObject(this, context, results, true))
        {
            var message = string.Join("; ", results.Select(result => result.ErrorMessage));
            throw new global::ValidationException(message);
        }
    }
}
