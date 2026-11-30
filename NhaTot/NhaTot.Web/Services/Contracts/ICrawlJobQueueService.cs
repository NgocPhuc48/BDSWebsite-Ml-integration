namespace NhaTot.Web.Services.Contracts;

public sealed record CrawlEnqueueResult(
    long JobId,
    string CooldownKey,
    bool EnqueuedNew,
    bool ReusedExisting,
    DateTime CooldownUntilUtc,
    string Status,
    string Message);

public interface ICrawlJobQueueService
{
    Task<CrawlEnqueueResult> EnqueueOnDemandAsync(
        int? provinceId,
        int? wardId,
        int? propertyTypeId,
        string transactionType,
        long userId,
        long? targetId,
        CancellationToken ct = default);

    Task<int> ProcessPendingJobsAsync(CancellationToken ct = default);
}
