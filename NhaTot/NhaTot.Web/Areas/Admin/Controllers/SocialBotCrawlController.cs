using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using NhaTot.Web.Services;
using System.Security.Claims;
using System.Text.Json;

namespace NhaTot.Web.Areas.Admin.Controllers;

public partial class SocialBotController
{
    [HttpGet]
    public IActionResult ToolCaoDuLieu() => View();

    private string CrawlOwner => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.Identity?.Name ?? throw new InvalidOperationException("Không xác định được tài khoản.");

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

        // Ưu tiên thêm các Group Facebook công khai mà Admin đang bật trong quản lý nguồn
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

        return Json(new
        {
            status = state.Status,
            message = state.Message,
            items = state.Posts.Values.ToList()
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
}
