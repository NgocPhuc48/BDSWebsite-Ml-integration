using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Services;

public sealed class NoOpMatchingNotificationService : IMatchingNotificationService
{
    public Task<BuyerMatchEvaluationResult> EvaluateNewBuyerTargetAsync(long targetId, CancellationToken ct = default) =>
        Task.FromResult(new BuyerMatchEvaluationResult(targetId, 0, 0, false, null, "Matching module pending M3."));

    public Task OnCrawlDataApprovedAsync(long rawDataId, CancellationToken ct = default) => Task.CompletedTask;

    public Task OnListingApprovedOrOptedInAsync(long listingId, CancellationToken ct = default) => Task.CompletedTask;

    public Task OnDemandLeadApprovedAsync(long leadId, CancellationToken ct = default) => Task.CompletedTask;
}
