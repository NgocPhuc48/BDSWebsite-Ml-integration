namespace NhaTot.Web.Services.Contracts;

public sealed record BuyerMatchEvaluationResult(
    long TargetId,
    int MatchCount,
    int EmailsEnqueued,
    bool CrawlQueued,
    long? CrawlJobId,
    string UserStatusMessage);

public interface IMatchingNotificationService
{
    Task<BuyerMatchEvaluationResult> EvaluateNewBuyerTargetAsync(long targetId, CancellationToken ct = default);
    Task OnCrawlDataApprovedAsync(long rawDataId, CancellationToken ct = default);
    Task OnListingApprovedOrOptedInAsync(long listingId, CancellationToken ct = default);
    Task OnDemandLeadApprovedAsync(long leadId, CancellationToken ct = default);
}
