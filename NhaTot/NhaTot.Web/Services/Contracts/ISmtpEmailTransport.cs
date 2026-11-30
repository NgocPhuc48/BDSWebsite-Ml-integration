namespace NhaTot.Web.Services.Contracts;

public sealed record EmailMessagePayload(
    string ToEmail,
    string? ToName,
    string Subject,
    string BodyHtml,
    string MessageId);

public enum SmtpSendOutcome
{
    Sent,
    TransientFailure,
    PermanentFailure,
    AmbiguousDisconnect
}

public sealed record SmtpSendResult(
    SmtpSendOutcome Outcome,
    string? SmtpResponse,
    string? ErrorMessage,
    DateTime? AcceptedAtUtc);

public interface ISmtpEmailTransport
{
    Task<SmtpSendResult> SendAsync(EmailMessagePayload message, SmtpOptions options, CancellationToken ct = default);
}
