using System.Net;
using System.Text.Json;
using LexVerse.Application.Account;
using LexVerse.Application.Feedback;
using LexVerse.Infrastructure.Feedback;
using Xunit;

namespace LexVerse.Translation.Tests;

public sealed class FeedbackTests
{
    private static readonly Uri Endpoint = new("https://api.example.test/me/feedback");

    [Theory]
    [InlineData("bug", 3, "", null)]
    [InlineData("idea", null, "Add hotkey", null)]
    [InlineData("unknown", 3, "text", "feedback-invalid-kind")]
    [InlineData("bug", 6, "text", "feedback-invalid-rating")]
    [InlineData("bug", null, "  a ", "feedback-empty")]
    public void Submission_ValidatesLikeTheServer(string kind, int? rating, string message, string? error) =>
        Assert.Equal(error, new FeedbackSubmission(kind, rating, message, "1.0.0.0").Validate());

    [Fact]
    public async Task Remote_PostsBearerJsonWithKeyAndOnlyFeedbackFields()
    {
        var handler = new RecordingHandler(HttpStatusCode.Created);
        using var client = new HttpClient(handler);
        var sender = new RemoteFeedbackSender(client, Endpoint, new StubAccounts());
        var key = Guid.NewGuid();
        await sender.SendAsync(new FeedbackSubmission("bug", 2, "  OCR misses text  ", "1.4.0.0"), key, TestContext.Current.CancellationToken);

        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal("/me/feedback", handler.Path);
        Assert.Equal("Bearer token", handler.Authorization);
        using var body = JsonDocument.Parse(handler.Body!);
        var names = body.RootElement.EnumerateObject().Select(property => property.Name).OrderBy(name => name).ToArray();
        Assert.Equal(["appVersion", "key", "kind", "message", "rating"], names);
        Assert.Equal(key.ToString("D"), body.RootElement.GetProperty("key").GetString());
        Assert.Equal("OCR misses text", body.RootElement.GetProperty("message").GetString());
        Assert.Equal(2, body.RootElement.GetProperty("rating").GetInt32());
    }

    [Fact]
    public async Task Remote_OmitsMissingRatingAndVersion()
    {
        var handler = new RecordingHandler(HttpStatusCode.Created);
        using var client = new HttpClient(handler);
        await new RemoteFeedbackSender(client, Endpoint, new StubAccounts())
            .SendAsync(new FeedbackSubmission("idea", null, "Add hotkey", null), Guid.NewGuid(), TestContext.Current.CancellationToken);
        using var body = JsonDocument.Parse(handler.Body!);
        Assert.False(body.RootElement.TryGetProperty("rating", out _));
        Assert.False(body.RootElement.TryGetProperty("appVersion", out _));
    }

    [Theory]
    [InlineData(401, "feedback-sign-in-required")]
    [InlineData(429, "feedback-rate-limited")]
    [InlineData(400, "feedback-rejected")]
    [InlineData(404, "feedback-unavailable")]
    [InlineData(503, "feedback-failed")]
    public async Task Remote_ClassifiesFailuresWithoutExposingResponse(int status, string code)
    {
        using var client = new HttpClient(new RecordingHandler((HttpStatusCode)status));
        var sender = new RemoteFeedbackSender(client, Endpoint, new StubAccounts());
        var error = await Assert.ThrowsAsync<FeedbackSendException>(() =>
            sender.SendAsync(new FeedbackSubmission("bug", 1, "", null), Guid.NewGuid(), TestContext.Current.CancellationToken));
        Assert.Equal(code, error.Code);
        Assert.Equal(code, error.Message);
    }

    [Fact]
    public async Task Remote_MapsSignedOutTimeoutAndInvalidInputBeforeSending()
    {
        var handler = new RecordingHandler(HttpStatusCode.Created, hang: true);
        using var client = new HttpClient(handler);
        var signedOut = new RemoteFeedbackSender(client, Endpoint, new StubAccounts(signedIn: false));
        Assert.Equal("feedback-sign-in-required", (await Assert.ThrowsAsync<FeedbackSendException>(() =>
            signedOut.SendAsync(new FeedbackSubmission("bug", 1, "", null), Guid.NewGuid(), TestContext.Current.CancellationToken))).Code);

        var slow = new RemoteFeedbackSender(client, Endpoint, new StubAccounts(), TimeSpan.FromMilliseconds(50));
        Assert.Equal("feedback-timeout", (await Assert.ThrowsAsync<FeedbackSendException>(() =>
            slow.SendAsync(new FeedbackSubmission("bug", 1, "", null), Guid.NewGuid(), TestContext.Current.CancellationToken))).Code);

        Assert.Equal("feedback-empty", (await Assert.ThrowsAsync<FeedbackSendException>(() =>
            slow.SendAsync(new FeedbackSubmission("bug", null, "", null), Guid.NewGuid(), TestContext.Current.CancellationToken))).Code);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public void Remote_RequiresHttpsEndpoint()
    {
        using var client = new HttpClient();
        Assert.ThrowsAny<ArgumentException>(() => new RemoteFeedbackSender(client, new Uri("http://api.example.test/me/feedback"), new StubAccounts()));
    }

    private sealed class RecordingHandler(HttpStatusCode status, bool hang = false) : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }
        public string? Path { get; private set; }
        public string? Authorization { get; private set; }
        public string? Body { get; private set; }
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Method = request.Method;
            Path = request.RequestUri!.AbsolutePath;
            Authorization = request.Headers.Authorization?.ToString();
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            if (hang) await Task.Delay(Timeout.Infinite, cancellationToken);
            return new(status) { Content = new StringContent("{\"id\":\"x\",\"secret\":\"private details\"}") };
        }
    }

    private sealed class StubAccounts(bool signedIn = true) : IAccountSessionProvider
    {
        public bool IsConfigured => true;
        public Task<AccountSession?> GetSessionAsync(CancellationToken cancellationToken = default) => Task.FromResult<AccountSession?>(null);
        public Task<AccountSession> SignInAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SignOutAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default) =>
            signedIn ? Task.FromResult("token") : throw new InvalidOperationException("Sign in is required.");
    }
}
