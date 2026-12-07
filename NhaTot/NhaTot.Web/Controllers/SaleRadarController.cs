using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NhaTot.Domain.Entities;
using NhaTot.Web.Models;
using NhaTot.Web.Services;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Controllers;

[Authorize]
public sealed class SaleRadarController(
    NhaTotDbContext db,
    SubscriptionService subscription,
    ISaleRadarService saleRadar) : Controller
{
    private const int PageSize = 15;

    private long GetCurrentUserId()
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return long.TryParse(raw, out var id) ? id : 0;
    }

    [HttpGet]
    public async Task<IActionResult> Index(
        long? channelId = null,
        string? status = "ALL",
        bool onlyWithPhone = false,
        int page = 1,
        CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var planStatus = await subscription.GetUserPlanStatusAsync(userId);
        var channels = await db.SaleWatchChannels
            .AsNoTracking()
            .Where(c => c.OwnerUserId == userId)
            .OrderByDescending(c => c.IsActive)
            .ThenByDescending(c => c.Id)
            .ToListAsync(ct);

        var normalizedStatus = (status ?? "ALL").Trim().ToUpperInvariant();
        if (normalizedStatus is not ("ALL" or "NEW" or "CONTACTED" or "IGNORED"))
            normalizedStatus = "ALL";

        var leadQuery = db.SocialCommentLeads
            .AsNoTracking()
            .Include(l => l.ChannelNavigation)
            .Where(l => l.OwnerUserId == userId);

        if (channelId.HasValue && channelId.Value > 0)
            leadQuery = leadQuery.Where(l => l.ChannelId == channelId.Value);
        if (normalizedStatus != "ALL")
            leadQuery = leadQuery.Where(l => l.Status == normalizedStatus);
        if (onlyWithPhone)
            leadQuery = leadQuery.Where(l => l.PhoneNumber != null && l.PhoneNumber != "");

        var totalLeads = await leadQuery.CountAsync(ct);
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalLeads / (double)PageSize));
        var currentPage = Math.Clamp(page, 1, totalPages);

        var leads = await leadQuery
            .OrderByDescending(l => l.CreatedAtUtc)
            .ThenByDescending(l => l.IntentScore)
            .Skip((currentPage - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync(ct);

        var logs = await db.SaleRadarScanLogs
            .AsNoTracking()
            .Include(x => x.ChannelNavigation)
            .Where(x => x.OwnerUserId == userId)
            .OrderByDescending(x => x.Id)
            .Take(8)
            .ToListAsync(ct);

        var apiKey = await saleRadar.TryGetVisibleApiKeyAsync(userId, ct);

        var vm = new SaleRadarIndexViewModel
        {
            PlanStatus = planStatus,
            Channels = channels,
            Leads = leads,
            RecentLogs = logs,
            ExtensionApiKey = apiKey,
            FilterChannelId = channelId,
            FilterStatus = normalizedStatus,
            OnlyWithPhone = onlyWithPhone,
            Pagination = new PaginationViewModel(currentPage, PageSize, totalLeads)
            {
                PageParamName = "page",
                ExtraQuery = new Dictionary<string, string>
                {
                    ["channelId"] = channelId?.ToString() ?? "",
                    ["status"] = normalizedStatus != "ALL" ? normalizedStatus : "",
                    ["onlyWithPhone"] = onlyWithPhone ? "true" : ""
                }.Where(kv => !string.IsNullOrEmpty(kv.Value))
                 .ToDictionary(kv => kv.Key, kv => kv.Value)
            }
        };

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddChannel(
        string? channelName,
        string? channelUrl,
        string? watchMode,
        int intervalMinutes = 60,
        int maxPostsPerScan = 10,
        bool notifyByEmail = true,
        CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var cleanUrl = (channelUrl ?? string.Empty).Trim();
        if (!Uri.TryCreate(cleanUrl, UriKind.Absolute, out var parsed)
            || !parsed.Host.Contains("facebook.com", StringComparison.OrdinalIgnoreCase))
        {
            TempData["ErrorMessage"] = "Vui lòng nhập đường dẫn Fanpage hoặc Nhóm Facebook hợp lệ (https://www.facebook.com/...).";
            return RedirectToAction(nameof(Index));
        }

        var plan = await subscription.GetUserPlanStatusAsync(userId);
        if (!User.IsInRole("Admin") && plan.ActiveWatchChannelsCount >= plan.MaxWatchChannels)
        {
            TempData["ErrorMessage"] = $"Gói {plan.PlanName} cho phép tối đa {plan.MaxWatchChannels} kênh theo dõi đang bật. Vui lòng tắt bớt kênh cũ hoặc nâng cấp Gói Pro (tối đa {SubscriptionService.ProMaxWatchChannels} kênh).";
            return RedirectToAction(nameof(Index));
        }

        var cleanName = string.IsNullOrWhiteSpace(channelName)
            ? parsed.AbsolutePath.Trim('/').Split('/').LastOrDefault() ?? "Kênh Facebook đối thủ"
            : channelName.Trim();
        var cleanMode = (watchMode ?? "BOTH").Trim().ToUpperInvariant();
        if (cleanMode is not ("COMMENTS" or "POSTS" or "BOTH")) cleanMode = "BOTH";
        var interval = intervalMinutes is 0 or 30 or 60 or 180 ? intervalMinutes : 60;
        if (!User.IsInRole("Admin") && !plan.IsPro && interval is > 0 and < 180)
        {
            interval = 180; // Gói Free đặt lịch tối thiểu 3 giờ/lần
        }

        var ch = new SaleWatchChannel
        {
            OwnerUserId = userId,
            ChannelName = cleanName.Length > 200 ? cleanName[..200] : cleanName,
            Platform = "FACEBOOK",
            ChannelUrl = cleanUrl.Length > 1000 ? cleanUrl[..1000] : cleanUrl,
            WatchMode = cleanMode,
            IntervalMinutes = interval,
            MaxPostsPerScan = Math.Clamp(maxPostsPerScan, 3, 20),
            IsActive = true,
            NotifyByEmail = notifyByEmail,
            NextScanAtUtc = interval > 0 ? DateTime.UtcNow.AddMinutes(interval) : null,
            LastStatus = "READY",
            CreatedAtUtc = DateTime.UtcNow
        };

        db.SaleWatchChannels.Add(ch);
        if (notifyByEmail)
        {
            var account = await db.NguoiDungs.FindAsync([userId], ct);
            if (account != null) account.EmailNotificationsEnabled = true;
        }
        await db.SaveChangesAsync(ct);

        TempData["SuccessMessage"] = $"Đã thêm kênh theo dõi \"{ch.ChannelName}\". Bạn có thể bấm Quét ngay hoặc dùng Chrome Extension trên kênh này.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ScanChannel(long id, CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var ch = await db.SaleWatchChannels.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (ch == null) return NotFound();
        if (ch.OwnerUserId != userId && !User.IsInRole("Admin")) return Forbid();

        var res = await saleRadar.ScanChannelAsync(id, "MANUAL", ct);
        TempData[res.Success ? "SuccessMessage" : "ErrorMessage"] = res.Message;
        return RedirectToAction(nameof(Index), new { channelId = id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleChannel(long id, CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var ch = await db.SaleWatchChannels.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (ch == null) return NotFound();
        if (ch.OwnerUserId != userId && !User.IsInRole("Admin")) return Forbid();

        ch.IsActive = !ch.IsActive;
        if (ch.IsActive && ch.IntervalMinutes > 0)
            ch.NextScanAtUtc = DateTime.UtcNow.AddMinutes(Math.Max(30, ch.IntervalMinutes));
        await db.SaveChangesAsync(ct);

        TempData["SuccessMessage"] = ch.IsActive ? $"Đã bật theo dõi \"{ch.ChannelName}\"." : $"Đã tạm dừng \"{ch.ChannelName}\".";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteChannel(long id, CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var ch = await db.SaleWatchChannels.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (ch == null) return NotFound();
        if (ch.OwnerUserId != userId && !User.IsInRole("Admin")) return Forbid();

        db.SaleWatchChannels.Remove(ch);
        await db.SaveChangesAsync(ct);

        TempData["SuccessMessage"] = $"Đã xóa kênh \"{ch.ChannelName}\".";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateLeadStatus(long id, string status, CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        var lead = await db.SocialCommentLeads.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (lead == null) return NotFound();
        if (lead.OwnerUserId != userId && !User.IsInRole("Admin")) return Forbid();

        var normalized = (status ?? string.Empty).Trim().ToUpperInvariant();
        if (normalized is "NEW" or "CONTACTED" or "IGNORED")
        {
            lead.Status = normalized;
            await db.SaveChangesAsync(ct);
            TempData["SuccessMessage"] = $"Đã cập nhật trạng thái khách \"{lead.CommenterName}\" sang {normalized}.";
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RegenerateExtensionKey(CancellationToken ct = default)
    {
        var userId = GetCurrentUserId();
        if (userId <= 0) return Challenge();

        await saleRadar.CreateOrRotateApiKeyAsync(userId, ct);
        TempData["SuccessMessage"] = "Đã tạo API Key mới cho Chrome Extension. Hãy copy và dán vào tiện ích trên trình duyệt Chrome của bạn.";
        return RedirectToAction(nameof(Index));
    }
}
