using NhaTot.Domain.Entities;

namespace NhaTot.Web.Services.Contracts;

public sealed record EmailEnqueueResult(
    long OutboxId,
    bool CreatedNew,
    string IdempotencyKey,
    string MessageId,
    string Status);

public interface IEmailOutboxService
{
    Task<EmailEnqueueResult> EnqueueMatchEmailAsync(
        MatchResult match,
        string recipientEmail,
        string subject,
        string bodyHtml,
        CancellationToken ct = default);

    Task<int> DispatchPendingAsync(CancellationToken ct = default);
}
