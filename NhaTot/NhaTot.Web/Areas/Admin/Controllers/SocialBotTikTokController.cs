using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using NhaTot.Web.Services;

namespace NhaTot.Web.Areas.Admin.Controllers;

public partial class SocialBotController
{
    [HttpGet]
    public IActionResult ToolCaoTikTok() => View();

    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult StartTikTokCrawl(
        [FromServices] TikTokPlaywrightService tiktok,
        [FromServices] IMemoryCache cache,
        string keyword,
        string region = "Nghệ An",
        int limit = 20,
        bool requirePrice = true)
    {
        keyword = (keyword ?? "").Trim();
        if (keyword.Length < 2)
            return BadRequest(new { message = "Vui lòng chọn hoặc nhập một từ khóa hợp lệ." });
        if (limit < 0)
            return BadRequest(new { message = "Số video mục tiêu phải từ 0 trở lên (nhập 0 để quét không giới hạn)." });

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

        var state = tiktok.StartCrawl(CrawlOwner, scopedKeyword, limit, location, keyword, requirePrice);
        cache.Set("crawl-keyword:" + state.RunId, $"TikTok: {keyword} (ở {location})", TimeSpan.FromHours(24));

        return Json(new
        {
            runId = state.RunId,
            keyword,
            scopedKeyword,
            location,
            limit
        });
    }

    [HttpGet]
    public IActionResult TikTokCrawlStatus(
        string runId,
        [FromServices] TikTokPlaywrightService tiktok)
    {
        if (string.IsNullOrWhiteSpace(runId)) return NotFound();
        var state = tiktok.GetRun(runId, CrawlOwner);
        if (state == null) return NotFound(new { message = "Không tìm thấy phiên cào TikTok." });

        var sortedClean = state.Videos.Values
            .OrderByDescending(v => TikTokPlaywrightService.ResolveVideoPostedUtc(v) ?? DateTime.MinValue)
            .ToList();
        if (state.RequestedLimit > 0 && sortedClean.Count > state.RequestedLimit)
            sortedClean = sortedClean.Take(state.RequestedLimit).ToList();

        var sortedNoise = state.NoiseVideos.Values
            .OrderByDescending(v => TikTokPlaywrightService.ResolveVideoPostedUtc(v) ?? DateTime.MinValue)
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
    public IActionResult StopTikTokCrawl(
        string runId,
        [FromServices] TikTokPlaywrightService tiktok)
    {
        if (string.IsNullOrWhiteSpace(runId) || !tiktok.AbortRun(runId, CrawlOwner))
            return NotFound(new { message = "Không tìm thấy phiên đang chạy để dừng." });

        return Json(new { success = true });
    }
}
