using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Areas.Admin.Controllers;

public partial class SocialBotController
{
    [HttpGet]
    public async Task<IActionResult> ToolCaoDuLieu()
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

        ViewBag.Sources = sources;
        ViewBag.RecentRuns = recentRuns;
        ViewBag.RecentJobs = recentJobs;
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
}
