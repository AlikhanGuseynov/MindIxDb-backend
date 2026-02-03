using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

public class ResendEmailSenderTests
{
    [Fact]
    public async Task SendAsync_SendsPostRequestWithExpectedPayload()
    {
        var handler = new TestHttpMessageHandler(new HttpResponseMessage(HttpStatusCode.OK));
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.resend.com/")
        };
        var options = Options.Create(new ResendOptions
        {
            ApiKey = "re_test_key",
            FromEmail = "MindIxDb <no-reply@example.com>",
            BaseUrl = "https://api.resend.com",
            Enabled = true
        });
        var sender = new ResendEmailSender(client, options, NullLogger<ResendEmailSender>.Instance);
        var message = new EmailMessage("user@example.com", "Subject", "<p>Hi</p>");

        await sender.SendAsync(message, CancellationToken.None);

        var request = handler.LastRequest;
        Assert.NotNull(request);
        Assert.Equal(HttpMethod.Post, request!.Method);
        Assert.EndsWith("/emails", request.RequestUri!.ToString());
        Assert.NotNull(request.Headers.Authorization);
        Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
        Assert.Equal("re_test_key", request.Headers.Authorization!.Parameter);

        var body = await request.Content!.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        Assert.Equal("MindIxDb <no-reply@example.com>", json.RootElement.GetProperty("from").GetString());
        Assert.Equal("Subject", json.RootElement.GetProperty("subject").GetString());
        Assert.Equal("<p>Hi</p>", json.RootElement.GetProperty("html").GetString());
        Assert.Equal("user@example.com", json.RootElement.GetProperty("to")[0].GetString());
    }

    private sealed class TestHttpMessageHandler : HttpMessageHandler
    {
        private readonly HttpResponseMessage _response;

        public TestHttpMessageHandler(HttpResponseMessage response)
        {
            _response = response;
        }

        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(_response);
        }
    }
}
