public class ResendOptions
{
    public string? ApiKey { get; set; }
    public string? FromEmail { get; set; }
    public string BaseUrl { get; set; } = "https://api.resend.com";
    public bool Enabled { get; set; } = true;
}
