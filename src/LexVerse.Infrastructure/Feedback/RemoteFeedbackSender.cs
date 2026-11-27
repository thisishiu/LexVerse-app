using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using LexVerse.Application.Account;
using LexVerse.Application.Feedback;
using LexVerse.Infrastructure.Commerce;

namespace LexVerse.Infrastructure.Feedback;

/// <summary>Posts feedback to <c>/me/feedback</c> with the signed-in account's bearer token.</summary>
public sealed class RemoteFeedbackSender : IFeedbackSender
{
    private const int MaximumResponseBytes = 4 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly HttpClient _httpClient;
    private readonly Uri _endpoint;
    private readonly IAccountSessionProvider _accounts;
    private readonly TimeSpan _timeout;

    public RemoteFeedbackSender(HttpClient httpClient, Uri endpoint, IAccountSessionProvider accounts, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        RemoteProductCatalogProvider.ValidateHttps(endpoint, nameof(endpoint));
        ArgumentNullException.ThrowIfNull(accounts);
        _httpClient = httpClient;
        _endpoint = endpoint;
        _accounts = accounts;
        _timeout = timeout ?? TimeSpan.FromSeconds(10);
        if (_timeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(timeout));
    }

    public bool IsConfigured => _accounts.IsConfigured;

    public async Task SendAsync(FeedbackSubmission submission, Guid idempotencyKey, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(submission);
        if (submission.Validate() is { } invalid) throw new FeedbackSendException(invalid);
        string token;
        try
        {
            token = await _accounts.GetAccessTokenAsync(cancellationToken);
        }
        catch (InvalidOperationException exception)
        {
            // The account provider reports "sign in required / session expired" this way.
            throw new FeedbackSendException("feedback-sign-in-required", exception);
        }

        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, _endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            var body = new Dictionary<string, object?>
            {
                ["key"] = idempotencyKey.ToString("D"),
                ["kind"] = submission.Kind,
                ["message"] = submission.Message.Trim(),
            };
            if (submission.Rating is { } rating) body["rating"] = rating;
            if (!string.IsNullOrWhiteSpace(submission.AppVersion)) body["appVersion"] = submission.AppVersion;
            request.Content = new StringContent(JsonSerializer.Serialize(body, JsonOptions), Encoding.UTF8, "application/json");
            _ = await HttpJson.ReadBoundedAsync(_httpClient, request, MaximumResponseBytes, _timeout, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (OperationCanceledException exception) { throw new FeedbackSendException("feedback-timeout", exception); }
        catch (HttpRequestException exception)
        {
            throw new FeedbackSendException(exception.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "feedback-sign-in-required",
                HttpStatusCode.TooManyRequests => "feedback-rate-limited",
                HttpStatusCode.BadRequest => "feedback-rejected",
                HttpStatusCode.NotFound => "feedback-unavailable",
                _ => "feedback-failed"
            }, exception);
        }
        catch (InvalidOperationException exception)
        {
            throw new FeedbackSendException("feedback-failed", exception);
        }
    }
}
