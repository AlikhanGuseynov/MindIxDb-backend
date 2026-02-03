using Xunit;

public class EmailTemplateRendererTests
{
    [Fact]
    public void Render_ReplacesTokens()
    {
        var renderer = new EmailTemplateRenderer();
        var template = "Code: {{OTP_CODE}}, Link: {{MAGIC_LINK}}";
        var result = renderer.Render(template, new Dictionary<string, string>
        {
            ["OTP_CODE"] = "123456",
            ["MAGIC_LINK"] = "https://example.com"
        });

        Assert.Equal("Code: 123456, Link: https://example.com", result);
    }

    [Fact]
    public void Render_MissingToken_ThrowsValidationException()
    {
        var renderer = new EmailTemplateRenderer();
        var template = "Code: {{OTP_CODE}}, Link: {{MAGIC_LINK}}";

        Assert.Throws<ValidationException>(() => renderer.Render(template, new Dictionary<string, string>
        {
            ["OTP_CODE"] = "123456"
        }));
    }
}
