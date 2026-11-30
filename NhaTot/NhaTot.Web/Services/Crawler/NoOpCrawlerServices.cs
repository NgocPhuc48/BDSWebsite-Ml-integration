using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Services.Crawler;

public sealed class NoOpPublicWebCrawlerService : IPublicWebCrawlerService
{
    public Task<CrawlRunResult> RunSourceAsync(int sourceId, string triggerType, CancellationToken ct = default) =>
        Task.FromResult(new CrawlRunResult(null, 0, "IDLE", "Crawler module pending M2.", 0, 0, 0, 0, 0, Array.Empty<long>()));

    public Task<CrawlRunResult> RunAllActiveAsync(string triggerType, int? provinceId = null, int? propertyTypeId = null, CancellationToken ct = default) =>
        Task.FromResult(new CrawlRunResult(null, 0, "IDLE", "Crawler module pending M2.", 0, 0, 0, 0, 0, Array.Empty<long>()));
}

public sealed class NoOpCrawlJobQueueService : ICrawlJobQueueService
{
    public Task<CrawlEnqueueResult> EnqueueOnDemandAsync(
        int? provinceId,
        int? wardId,
        int? propertyTypeId,
        string transactionType,
        long userId,
        long? targetId,
        CancellationToken ct = default)
    {
        var key = $"{provinceId?.ToString() ?? "*"}:{wardId?.ToString() ?? "*"}:{propertyTypeId?.ToString() ?? "*"}:{transactionType}";
        return Task.FromResult(new CrawlEnqueueResult(0, key, false, false, DateTime.UtcNow.AddMinutes(15), "PENDING", "Đang tự động quét thêm nguồn ngoài"));
    }

    public Task<int> ProcessPendingJobsAsync(CancellationToken ct = default) => Task.FromResult(0);
}
