using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using NhaTot.Web.Services;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Areas.Admin.Controllers;

public partial class SocialBotController
{
    private string CrawlOwner => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.Identity?.Name ?? throw new InvalidOperationException("Không xác định được tài khoản.");

    [HttpGet]
    public IActionResult ToolCaoDuLieu() => View();

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> StartFacebookCrawl(
        [FromServices] FacebookPlaywrightService facebook,
        [FromServices] IMemoryCache cache,
        string keyword,
        string region = "Nghệ An",
        int limit = 50,
        int maxGroups = 10,
        bool requirePrice = true)
    {
        keyword = (keyword ?? "").Trim();
        if (keyword.Length < 2)
            return BadRequest(new { message = "Vui lòng chọn một từ khóa hợp lệ." });
        if (limit < 0)
            return BadRequest(new { message = "Số bài / lần phải từ 0 trở lên (nhập 0 để quét không giới hạn)." });
        if (maxGroups < 0)
            return BadRequest(new { message = "Số nhóm muốn quét phải từ 0 trở lên (nhập 0 để quét tất cả nhóm tìm thấy)." });

        var location = region?.Trim() == "Hà Tĩnh" ? "Hà Tĩnh" : "Nghệ An";
        var effectiveKeyword = keyword.ToLowerInvariant() switch
        {
            "mua bán nhà" => "mua bán nhà",
            "mua bán đất" => "mua bán đất",
            "mua bất động sản" => "mua bán bất động sản",
            "thuê nhà" => "cho thuê nhà",
            "thuê đất" => "cho thuê đất",
            "thuê bất động sản" => "cho thuê bất động sản",
            _ => keyword
        };

        var scopedKeyword = effectiveKeyword.Contains(location, StringComparison.OrdinalIgnoreCase)
            ? effectiveKeyword
            : $"{effectiveKeyword} ở {location}";

        Response.Cookies.Append("nhatot_only_priced", requirePrice ? "1" : "0", new CookieOptions
        {
            Path = "/",
            Expires = DateTimeOffset.UtcNow.AddDays(30),
            SameSite = SameSiteMode.Lax
        });

        var extraGroups = await _context.NguonDuLieus
            .AsNoTracking()
            .Where(n => n.TrangThai == "ACTIVE" && n.DiaChiWebsite != null && n.DiaChiWebsite.Contains("facebook.com/groups/"))
            .Select(n => n.DiaChiWebsite!)
            .ToArrayAsync(HttpContext.RequestAborted);

        var state = facebook.StartCrawl(CrawlOwner, scopedKeyword, limit, location, keyword, requirePrice, extraGroups, maxGroups);
        cache.Set("crawl-keyword:" + state.RunId, $"Facebook: {keyword} (ở {location})", TimeSpan.FromHours(24));

        return Json(new
        {
            runId = state.RunId,
            keyword,
            scopedKeyword,
            location,
            limit,
            maxGroups
        });
    }

    [HttpGet]
    public IActionResult FacebookCrawlStatus(
        string runId,
        [FromServices] FacebookPlaywrightService facebook)
    {
        if (string.IsNullOrWhiteSpace(runId)) return NotFound();
        var state = facebook.GetRun(runId, CrawlOwner);
        if (state == null) return NotFound(new { message = "Không tìm thấy phiên cào Facebook." });

        var sortedClean = state.Posts.Values
            .OrderByDescending(p => Services.Crawler.FacebookCommentScannerService.ParseSocialTimestampUtc(p.PostedAt) ?? DateTime.MinValue)
            .ToList();
        if (state.RequestedLimit > 0 && sortedClean.Count > state.RequestedLimit)
            sortedClean = sortedClean.Take(state.RequestedLimit).ToList();

        var sortedNoise = state.NoisePosts.Values
            .OrderByDescending(p => Services.Crawler.FacebookCommentScannerService.ParseSocialTimestampUtc(p.PostedAt) ?? DateTime.MinValue)
            .ToList();

        return Json(new
        {
            status = state.Status,
            message = state.Message,
            items = sortedClean,
            noiseItems = sortedNoise
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult StopFacebookCrawl(
        string runId,
        [FromServices] FacebookPlaywrightService facebook)
    {
        if (string.IsNullOrWhiteSpace(runId) || !facebook.AbortRun(runId, CrawlOwner))
            return NotFound(new { message = "Không tìm thấy phiên đang chạy để dừng." });

        return Json(new { success = true });
    }

    public sealed record SaveKeywordPostsRequest(string? Keyword, string? RunId, JsonElement Items, bool? RequirePrice = null);

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveKeywordPosts([FromBody] SaveKeywordPostsRequest payload,
        [FromServices] CrawlImportService importer, [FromServices] IMemoryCache cache)
    {
        if (payload is null || payload.Items.ValueKind != JsonValueKind.Array || payload.Items.GetArrayLength() == 0)
            return BadRequest(new { message = "Không có bài viết hợp lệ để lưu." });

        var keyword = payload.Keyword;
        if (string.IsNullOrWhiteSpace(keyword) && !string.IsNullOrWhiteSpace(payload.RunId))
            cache.TryGetValue("crawl-keyword:" + payload.RunId, out keyword);

        var mustHavePrice = payload.RequirePrice ?? (Request.Cookies["nhatot_only_priced"] != "0");
        if (payload.RequirePrice.HasValue)
        {
            Response.Cookies.Append("nhatot_only_priced", mustHavePrice ? "1" : "0", new CookieOptions
            {
                Path = "/",
                Expires = DateTimeOffset.UtcNow.AddDays(30),
                SameSite = SameSiteMode.Lax
            });
        }

        try
        {
            var result = await importer.ImportKeywordPostsAsync(payload.Items, keyword ?? "Facebook", payload.RunId, HttpContext.RequestAborted, mustHavePrice);
            return Json(new { saved = result.Saved, duplicate = result.Duplicate, skipped = result.Skipped });
        }
        catch (Microsoft.Data.SqlClient.SqlException)
        {
            return StatusCode(503, new { message = "Không lưu được vào database. Kiểm tra kết nối hoặc thử lại." });
        }
        catch (DbUpdateException)
        {
            return StatusCode(503, new { message = "Không lưu được dữ liệu. Kiểm tra schema database rồi thử lại." });
        }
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
