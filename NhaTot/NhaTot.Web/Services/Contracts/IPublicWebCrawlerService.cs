namespace NhaTot.Web.Services.Contracts;

public sealed record CrawlRunResult(
    long? CrawlRunId,
    int SourcesProcessed,
    string Status,
    string? StopReason,
    int DiscoveredCount,
    int InsertedCount,
    int UpdatedCount,
    int DuplicateCount,
    int ErrorCount,
    IReadOnlyList<long> CrawlRunIds);

public interface IPublicWebCrawlerService
{
    Task<CrawlRunResult> RunSourceAsync(int sourceId, string triggerType, CancellationToken ct = default);
    Task<CrawlRunResult> RunAllActiveAsync(string triggerType, int? provinceId = null, int? propertyTypeId = null, CancellationToken ct = default);
}
