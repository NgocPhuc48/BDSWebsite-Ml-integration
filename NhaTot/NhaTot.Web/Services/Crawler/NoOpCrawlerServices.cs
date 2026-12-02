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

public sealed class NoOpMultiSourcePlaywrightCrawler : IMultiSourcePlaywrightCrawler
{
    public Task<MultiSourceCrawlReport> RunForJobAsync(NhaTot.Domain.Entities.CrawlJob job, CancellationToken ct = default) =>
        Task.FromResult(new MultiSourceCrawlReport(job.Id, "", Array.Empty<SourceCrawlSummary>(), 0, 0, 0, 0));

    public Task<MultiSourceCrawlReport> RunAsync(MultiSourceCrawlRequest request, CancellationToken ct = default) =>
        Task.FromResult(new MultiSourceCrawlReport(request.JobId, request.Keyword, Array.Empty<SourceCrawlSummary>(), 0, 0, 0, 0));

    public Task<MultiSourceCrawlReport> CrawlForTrainingAsync(
        IReadOnlyList<string> provinces,
        IReadOnlyList<string> sources,
        int maxPagesPerProvince = 3,
        CancellationToken ct = default) =>
        Task.FromResult(new MultiSourceCrawlReport(null, "ML Training (NoOp)", Array.Empty<SourceCrawlSummary>(), 0, 0, 0, 0));

    public Task<MultiSourceCrawlReport> CrawlDemandForListingAsync(
        long listingId,
        IReadOnlyList<string>? sources = null,
        int maxItemsPerSource = 15,
        CancellationToken ct = default) =>
        Task.FromResult(new MultiSourceCrawlReport(null, "Demand Social (NoOp)", Array.Empty<SourceCrawlSummary>(), 0, 0, 0, 0));

    public Task<(bool LoggedIn, string Message)> GetFacebookSessionStatusAsync(CancellationToken ct = default) =>
        Task.FromResult((false, "Chưa đăng nhập Facebook."));

    public Task<(bool Success, string Message)> OpenFacebookLoginWindowAsync(CancellationToken ct = default) =>
        Task.FromResult((false, "Crawler Playwright chưa được bật."));

    public Task<(bool Success, string Message)> SaveFacebookCookiesAsync(string rawCookieJson, CancellationToken ct = default) =>
        Task.FromResult((false, "Crawler Playwright chưa được bật."));

    public Task<IReadOnlyList<string>> GetFacebookGroupUrlsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());

    public Task<(bool Success, string Message)> SaveFacebookGroupUrlsAsync(string rawUrls, CancellationToken ct = default) =>
        Task.FromResult((false, "Crawler Playwright chưa được bật."));
}
