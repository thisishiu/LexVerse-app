namespace LexVerse.Application.Feedback;

/// <summary>
/// User feedback sent to the LexVerse server. Metadata only: never translated
/// text, captured images or window titles.
/// </summary>
public sealed record FeedbackSubmission(string Kind, int? Rating, string Message, string? AppVersion)
{
    public const int MaximumMessageLength = 2000;
    public static readonly IReadOnlySet<string> Kinds = new HashSet<string>(StringComparer.Ordinal) { "bug", "idea", "praise", "other" };

    /// <summary>Returns an error code, or null when the submission is valid.</summary>
    public string? Validate()
    {
        if (!Kinds.Contains(Kind)) return "feedback-invalid-kind";
        if (Rating is < 1 or > 5) return "feedback-invalid-rating";
        if (Message.Length > MaximumMessageLength) return "feedback-too-long";
        if (Rating is null && Message.Trim().Length < 3) return "feedback-empty";
        return null;
    }
}

public interface IFeedbackSender
{
    bool IsConfigured { get; }

    /// <summary>Sends once; the idempotency key makes a retry of the same submission safe.</summary>
    Task SendAsync(FeedbackSubmission submission, Guid idempotencyKey, CancellationToken cancellationToken = default);
}

public sealed class FeedbackSendException(string code, Exception? innerException = null) : Exception(code, innerException)
{
    public string Code { get; } = code;
}

public sealed class UnavailableFeedbackSender : IFeedbackSender
{
    public bool IsConfigured => false;

    public Task SendAsync(FeedbackSubmission submission, Guid idempotencyKey, CancellationToken cancellationToken = default) =>
        throw new FeedbackSendException("feedback-unavailable");
}
