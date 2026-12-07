using NhaTot.Domain.Entities;

namespace NhaTot.Web.Services.Contracts;

public sealed record MultiSourceCrawlRequest(
    string Keyword,
    string Province = "Nghệ An",
    string TransactionType = "BAN",
    int? PropertyTypeId = null,
    IReadOnlyList<string>? Sources = null,
    int MaxItemsPerSource = 15,
    bool AutoApproveClean = true,
    long? JobId = null,
    int MaxPages = 1,
    bool TrainingOnly = false,
    bool DemandOnly = false,
    IReadOnlyList<string>? CustomFacebookUrls = null);

public sealed record SourceCrawlSummary(
    string SourceKey,
    string SourceName,
    string Status,
    int Discovered,
    int Inserted,
    int Duplicate,
    int AutoApproved,
    int Matched,
    string? Message,
    int FilteredOut = 0);

public sealed record MultiSourceCrawlReport(
    long? JobId,
    string Keyword,
    IReadOnlyList<SourceCrawlSummary> Sources,
    int TotalDiscovered,
    int TotalInserted,
    int TotalAutoApproved,
    int TotalMatched,
    int TotalFilteredOut = 0);

public interface IMultiSourcePlaywrightCrawler
{
    Task<MultiSourceCrawlReport> RunForJobAsync(CrawlJob job, CancellationToken ct = default);
    Task<MultiSourceCrawlReport> RunAsync(MultiSourceCrawlRequest request, CancellationToken ct = default);
    Task<MultiSourceCrawlReport> CrawlForTrainingAsync(
        IReadOnlyList<string> provinces,
        IReadOnlyList<string> sources,
        int maxPagesPerProvince = 3,
        CancellationToken ct = default);
    Task<MultiSourceCrawlReport> CrawlDemandForListingAsync(
        long listingId,
        IReadOnlyList<string>? sources = null,
        int maxItemsPerSource = 15,
        CancellationToken ct = default);
    Task<(bool LoggedIn, string Message)> GetFacebookSessionStatusAsync(CancellationToken ct = default);
    Task<(bool Success, string Message)> OpenFacebookLoginWindowAsync(CancellationToken ct = default);
    Task<(bool Success, string Message)> SaveFacebookCookiesAsync(string rawCookieJson, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetFacebookGroupUrlsAsync(CancellationToken ct = default);
    Task<(bool Success, string Message)> SaveFacebookGroupUrlsAsync(string rawUrls, CancellationToken ct = default);
}
