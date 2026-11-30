using NhaTot.Domain.Entities;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Services.Email;

public sealed class NoOpEmailOutboxService : IEmailOutboxService
{
    public Task<EmailEnqueueResult> EnqueueMatchEmailAsync(
        MatchResult match,
        string recipientEmail,
        string subject,
        string bodyHtml,
        CancellationToken ct = default) =>
        Task.FromResult(new EmailEnqueueResult(0, false, match.DedupeKey, $"<{Guid.NewGuid():N}@nhatot.local>", "PENDING"));

    public Task<int> DispatchPendingAsync(CancellationToken ct = default) => Task.FromResult(0);
}

public sealed class NoOpSmtpEmailTransport : ISmtpEmailTransport
{
    public Task<SmtpSendResult> SendAsync(EmailMessagePayload message, SmtpOptions options, CancellationToken ct = default) =>
        Task.FromResult(new SmtpSendResult(SmtpSendOutcome.TransientFailure, null, "SMTP transport module pending M4.", null));
}
