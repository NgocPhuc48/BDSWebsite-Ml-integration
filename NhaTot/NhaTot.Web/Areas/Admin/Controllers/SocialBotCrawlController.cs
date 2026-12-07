using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Areas.Admin.Controllers;

public partial class SocialBotController
{
    [HttpGet]
    public async Task<IActionResult> ToolCaoDuLieu(
        [FromServices] IMultiSourcePlaywrightCrawler? multiCrawler = null)
    {
        var sources = await _context.NguonDuLieus
            .AsNoTracking()
            .OrderByDescending(n => n.MaNguon)
            .ToListAsync();
        var recentRuns = await _context.CrawlRuns
            .AsNoTracking()
            .Include(r => r.SourceNavigation)
            .OrderByDescending(r => r.StartedAtUtc)
            .Take(20)
            .ToListAsync();
        var recentJobs = await _context.CrawlJobs
            .AsNoTracking()
            .OrderByDescending(j => j.CreatedAtUtc)
            .Take(20)
            .ToListAsync();

        var (fbLoggedIn, fbStatusMsg) = multiCrawler != null
            ? await multiCrawler.GetFacebookSessionStatusAsync(HttpContext.RequestAborted)
            : (false, "Chưa đăng nhập Facebook.");
        var fbGroups = multiCrawler != null
            ? await multiCrawler.GetFacebookGroupUrlsAsync(HttpContext.RequestAborted)
            : Array.Empty<string>();

        ViewBag.Sources = sources;
        ViewBag.RecentRuns = recentRuns;
        ViewBag.RecentJobs = recentJobs;
        ViewBag.FbLoggedIn = fbLoggedIn;
        ViewBag.FbStatusMessage = fbStatusMsg;
        ViewBag.FacebookGroupsText = string.Join(Environment.NewLine, fbGroups);
        return View();
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RunNow(
        [FromServices] IPublicWebCrawlerService crawler,
        int? sourceId = null,
        CancellationToken ct = default)
    {
        if (sourceId.HasValue)
        {
            var staleThreshold = DateTime.UtcNow.AddMinutes(-15);
            var running = await _context.CrawlRuns
                .AsNoTracking()
                .Where(r => r.SourceId == sourceId.Value && r.Status == "RUNNING" && r.StartedAtUtc >= staleThreshold)
                .OrderByDescending(r => r.Id)
                .FirstOrDefaultAsync(ct);
            if (running != null)
            {
                return Json(new
                {
                    crawlRunId = (long?)running.Id,
                    sourcesProcessed = 0,
                    status = "ALREADY_RUNNING",
                    stopReason = "Nguồn này đang có lượt quét đang chạy.",
                    discoveredCount = 0,
                    insertedCount = 0,
                    updatedCount = 0,
                    duplicateCount = 0,
                    errorCount = 0
                });
            }
        }

        var result = sourceId.HasValue
            ? await crawler.RunSourceAsync(sourceId.Value, "MANUAL", ct)
            : await crawler.RunAllActiveAsync("MANUAL", ct: ct);

        return Json(new
        {
            crawlRunId = result.CrawlRunId,
            sourcesProcessed = result.SourcesProcessed,
            status = result.Status,
            stopReason = result.StopReason,
            discoveredCount = result.DiscoveredCount,
            insertedCount = result.InsertedCount,
            updatedCount = result.UpdatedCount,
            duplicateCount = result.DuplicateCount,
            errorCount = result.ErrorCount
        });
    }

    [HttpGet]
    public async Task<IActionResult> CrawlStatus()
    {
        var runs = await _context.CrawlRuns
            .AsNoTracking()
            .Include(r => r.SourceNavigation)
            .OrderByDescending(r => r.StartedAtUtc)
            .Take(20)
            .Select(r => new
            {
                r.Id,
                SourceName = r.SourceNavigation != null ? r.SourceNavigation.TenNguon : "Tất cả nguồn",
                r.TriggerType,
                r.Status,
                r.StopReason,
                r.DiscoveredCount,
                r.InsertedCount,
                r.UpdatedCount,
                r.DuplicateCount,
                r.ErrorCount,
                r.UserSharedCount,
                r.StartedAtUtc,
                r.CompletedAtUtc
            })
            .ToListAsync(HttpContext.RequestAborted);

        return Json(new { runs });
    }

    public sealed record MultiSourceRunInput(
        string? Keyword,
        string? Province,
        string? TransactionType,
        string[]? Sources,
        int MaxItemsPerSource = 20,
        bool AutoApproveClean = true,
        string? CustomFacebookUrls = null);

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RunMultiSource(
        [FromBody] MultiSourceRunInput input,
        [FromServices] IMultiSourcePlaywrightCrawler multiCrawler,
        CancellationToken ct = default)
    {
        var keyword = string.IsNullOrWhiteSpace(input.Keyword) ? "mua bán bất động sản" : input.Keyword.Trim();
        var province = string.Equals(input.Province?.Trim(), "Hà Tĩnh", StringComparison.OrdinalIgnoreCase) ? "Hà Tĩnh" : "Nghệ An";
        var tx = string.Equals(input.TransactionType?.Trim(), "CHO_THUE", StringComparison.OrdinalIgnoreCase) ? "CHO_THUE" : "BAN";
        var max = Math.Clamp(input.MaxItemsPerSource <= 0 ? 20 : input.MaxItemsPerSource, 1, 100);
        var customFbUrls = (input.CustomFacebookUrls ?? string.Empty)
            .Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Host.Contains("facebook.com", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var report = await multiCrawler.RunAsync(new MultiSourceCrawlRequest(
            Keyword: keyword,
            Province: province,
            TransactionType: tx,
            PropertyTypeId: null,
            Sources: input.Sources,
            MaxItemsPerSource: max,
            AutoApproveClean: input.AutoApproveClean,
            CustomFacebookUrls: customFbUrls.Length > 0 ? customFbUrls : null), ct);

        return Json(report);
    }

    public sealed record SaveFbCookiesInput(string? CookiesJson);
    public sealed record SaveFbGroupsInput(string? GroupUrls);

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> OpenFacebookLogin(
        [FromServices] IMultiSourcePlaywrightCrawler multiCrawler,
        CancellationToken ct = default)
    {
        var (success, message) = await multiCrawler.OpenFacebookLoginWindowAsync(ct);
        return Json(new { success, message });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveFacebookCookies(
        [FromBody] SaveFbCookiesInput input,
        [FromServices] IMultiSourcePlaywrightCrawler multiCrawler,
        CancellationToken ct = default)
    {
        var (success, message) = await multiCrawler.SaveFacebookCookiesAsync(input.CookiesJson ?? "", ct);
        return Json(new { success, message });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveFacebookGroups(
        [FromBody] SaveFbGroupsInput input,
        [FromServices] IMultiSourcePlaywrightCrawler multiCrawler,
        CancellationToken ct = default)
    {
        var (success, message) = await multiCrawler.SaveFacebookGroupUrlsAsync(input.GroupUrls ?? "", ct);
        return Json(new { success, message });
    }
}
