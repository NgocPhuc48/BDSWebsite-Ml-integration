using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NhaTot.Domain.Entities;
using NhaTot.Web.Areas.Admin.Models;
using NhaTot.Web.Services.Contracts;
using NhaTot.Web.Services.Email;

namespace NhaTot.Web.Areas.Admin.Controllers;

[Area("Admin")]
[Authorize(Roles = "Admin")]
public sealed class EmailDeliveryController(
    NhaTotDbContext db,
    IOptions<SmtpOptions> smtpSettings,
    IEmailOutboxService outboxService) : Controller
{
    private const int DefaultPageSize = 25;

    [HttpGet]
    public async Task<IActionResult> Index(
        string? status = "ALL",
        string? recipientType = "ALL",
        string? q = null,
        int page = 1,
        [FromServices] ISmtpRuntimeConfigStore? runtimeConfig = null,
        CancellationToken ct = default)
    {
        var normalizedStatus = NormalizeStatusFilter(status);
        var normalizedType = NormalizeRecipientTypeFilter(recipientType);
        var search = (q ?? string.Empty).Trim();
        var currentPage = Math.Max(1, page);

        var statusCounts = await db.EmailOutboxes
            .AsNoTracking()
            .GroupBy(x => x.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        int CountFor(string s) => statusCounts.FirstOrDefault(x => x.Status == s)?.Count ?? 0;

        var sentTimings = await db.EmailOutboxes
            .AsNoTracking()
            .Where(x => x.Status == EmailOutboxService.StatusSent)
            .Select(x => new
            {
                Sent = x.SentAtUtc ?? x.SmtpAcceptedAtUtc,
                Start = x.MatchResultNavigation != null
                    ? (x.MatchResultNavigation.ApprovedAtUtc ?? x.MatchResultNavigation.CreatedAtUtc)
                    : x.CreatedAtUtc
            })
            .ToListAsync(ct);

        var withinSlaCount = sentTimings.Count(x => x.Sent.HasValue && (x.Sent.Value - x.Start).TotalSeconds <= 600.0);

        var query = db.EmailOutboxes
            .AsNoTracking()
            .Include(x => x.MatchResultNavigation)
            .AsQueryable();

        if (normalizedStatus != "ALL")
        {
            query = query.Where(x => x.Status == normalizedStatus);
        }

        if (normalizedType != "ALL")
        {
            query = query.Where(x => x.RecipientType == normalizedType);
        }

        if (!string.IsNullOrEmpty(search))
        {
            query = query.Where(x =>
                x.RecipientEmail.Contains(search)
                || x.Subject.Contains(search)
                || x.MessageId.Contains(search)
                || x.IdempotencyKey.Contains(search));
        }

        var totalFiltered = await query.CountAsync(ct);
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalFiltered / (double)DefaultPageSize));
        if (currentPage > totalPages)
        {
            currentPage = totalPages;
        }

        var rows = await query
            .OrderByDescending(x => x.Id)
            .Skip((currentPage - 1) * DefaultPageSize)
            .Take(DefaultPageSize)
            .ToListAsync(ct);

        var options = ResolveOptions(runtimeConfig);
        var items = rows.Select(x => new AdminEmailDeliveryItemDto
        {
            Id = x.Id,
            MatchResultId = x.MatchResultId,
            IdempotencyKey = x.IdempotencyKey,
            RecipientType = x.RecipientType,
            RecipientUserId = x.RecipientUserId,
            RecipientEmail = x.RecipientEmail,
            Subject = x.Subject,
            MessageId = x.MessageId,
            Status = x.Status,
            AttemptCount = x.AttemptCount,
            MaxAttempts = x.MaxAttempts,
            NextAttemptAtUtc = x.NextAttemptAtUtc,
            LockedBy = x.LockedBy,
            LockedAtUtc = x.LockedAtUtc,
            LastErrorMasked = string.IsNullOrWhiteSpace(x.LastError)
                ? null
                : SmtpEmailTransport.RedactSecrets(x.LastError, options, 1000),
            CreatedAtUtc = x.CreatedAtUtc,
            SmtpAcceptedAtUtc = x.SmtpAcceptedAtUtc,
            SentAtUtc = x.SentAtUtc,
            SourceReceivedAtUtc = x.MatchResultNavigation?.SourceReceivedAtUtc,
            ApprovedAtUtc = x.MatchResultNavigation?.ApprovedAtUtc,
            MatchCreatedAtUtc = x.MatchResultNavigation?.CreatedAtUtc,
            TargetUrl = x.MatchResultNavigation?.TargetUrl,
            SourceUrl = x.MatchResultNavigation?.SourceUrl
        }).ToList();

        var vm = new AdminEmailDeliveryViewModel
        {
            FilterStatus = normalizedStatus,
            FilterRecipientType = normalizedType,
            SearchQuery = search,
            Page = currentPage,
            PageSize = DefaultPageSize,
            TotalFilteredCount = totalFiltered,
            TotalCount = statusCounts.Sum(x => x.Count),
            PendingCount = CountFor(EmailOutboxService.StatusPending),
            ProcessingCount = CountFor(EmailOutboxService.StatusProcessing),
            SentCount = CountFor(EmailOutboxService.StatusSent),
            FailedCount = CountFor(EmailOutboxService.StatusFailed),
            NeedsReconciliationCount = CountFor(EmailOutboxService.StatusNeedsReconciliation),
            CancelledCount = CountFor(EmailOutboxService.StatusCancelled),
            WithinSlaCount = withinSlaCount,
            SmtpConfigured = options.IsConfigured,
            SmtpHostMasked = MaskHost(options.Host),
            SmtpPort = options.Port,
            SmtpTlsMode = DescribeTlsMode(options),
            SmtpFromAddress = string.IsNullOrWhiteSpace(options.ResolveFromAddress()) ? "—" : options.ResolveFromAddress(),
            SmtpAuthEnabled = !string.IsNullOrWhiteSpace(options.Username),
            SmtpFromRuntimeStore = runtimeConfig?.HasRuntimeOverride ?? false,
            SmtpFromName = string.IsNullOrWhiteSpace(options.FromName) ? "Nhà Tốt" : options.FromName,
            SmtpHostInput = string.IsNullOrWhiteSpace(options.Host) ? "smtp.gmail.com" : options.Host,
            Items = items
        };

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reconcile(
        long id,
        string resolution,
        string? note = null,
        [FromServices] ISmtpRuntimeConfigStore? runtimeConfig = null,
        CancellationToken ct = default)
    {
        var row = await db.EmailOutboxes.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (row is null)
        {
            TempData["ErrorMessage"] = $"Không tìm thấy bản ghi EmailOutbox #{id}.";
            return RedirectToAction(nameof(Index));
        }

        var normalizedResolution = (resolution ?? string.Empty).Trim().ToUpperInvariant();
        if (row.Status is not (EmailOutboxService.StatusNeedsReconciliation or EmailOutboxService.StatusFailed or EmailOutboxService.StatusPending))
        {
            TempData["ErrorMessage"] = $"EmailOutbox #{id} đang ở trạng thái {row.Status}, không thể đối soát thủ công.";
            return RedirectToAction(nameof(Index));
        }

        if (row.Status == EmailOutboxService.StatusPending && normalizedResolution != "CANCEL")
        {
            TempData["ErrorMessage"] = $"EmailOutbox #{id} đang ở trạng thái PENDING; chỉ hỗ trợ CANCEL từ màn hình đối soát.";
            return RedirectToAction(nameof(Index));
        }

        var options = ResolveOptions(runtimeConfig);
        var now = DateTime.UtcNow;
        row.LockedBy = null;
        row.LockedAtUtc = null;

        switch (normalizedResolution)
        {
            case "MARK_SENT":
                row.Status = EmailOutboxService.StatusSent;
                row.SentAtUtc ??= now;
                row.SmtpAcceptedAtUtc ??= row.SentAtUtc;
                row.NextAttemptAtUtc = null;
                row.LastError = BuildAdminNote("Admin đối soát: xác nhận ĐÃ GỬI (MARK_SENT)", note, options);
                TempData["SuccessMessage"] = $"Đã xác nhận SENT cho EmailOutbox #{id}.";
                break;

            case "REQUEUE":
                row.Status = EmailOutboxService.StatusPending;
                row.NextAttemptAtUtc = now;
                if (row.AttemptCount >= row.MaxAttempts)
                {
                    row.MaxAttempts = row.AttemptCount + 1;
                }
                row.LastError = BuildAdminNote("Admin đối soát: đưa lại hàng đợi (REQUEUE)", note, options);
                TempData["SuccessMessage"] = $"Đã đưa EmailOutbox #{id} trở lại hàng đợi PENDING.";
                break;

            case "MARK_FAILED":
                row.Status = EmailOutboxService.StatusFailed;
                row.NextAttemptAtUtc = null;
                row.LastError = BuildAdminNote("Admin đối soát: xác nhận THẤT BẠI (MARK_FAILED)", note, options);
                TempData["SuccessMessage"] = $"Đã đánh dấu FAILED cho EmailOutbox #{id}.";
                break;

            case "CANCEL":
                row.Status = EmailOutboxService.StatusCancelled;
                row.NextAttemptAtUtc = null;
                row.LastError = BuildAdminNote("Admin đối soát: đã HỦY (CANCEL)", note, options);
                TempData["SuccessMessage"] = $"Đã hủy gửi EmailOutbox #{id}.";
                break;

            default:
                TempData["ErrorMessage"] = "Thao tác đối soát không hợp lệ.";
                return RedirectToAction(nameof(Index));
        }

        await db.SaveChangesAsync(ct);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Acknowledge(long id, string? resolution = "MARK_FAILED", string? note = null, CancellationToken ct = default) =>
        Reconcile(id, string.IsNullOrWhiteSpace(resolution) ? "MARK_FAILED" : resolution, note, null, ct);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DispatchNow(
        [FromServices] ISmtpRuntimeConfigStore? runtimeConfig = null,
        CancellationToken ct = default)
    {
        if (!ResolveOptions(runtimeConfig).IsConfigured)
        {
            TempData["InfoMessage"] = "SMTP chưa được cấu hình. Hãy nhập Gmail & App Password ở thẻ Cấu hình nhanh Gmail SMTP bên dưới rồi bấm Lưu.";
            return RedirectToAction(nameof(Index));
        }

        var dispatched = await outboxService.DispatchPendingAsync(ct);
        TempData["SuccessMessage"] = $"Đã chạy xử lý hàng đợi email ngay: {dispatched} email được SMTP tiếp nhận thành công.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendTestEmail(
        string? toEmail,
        [FromServices] ISmtpEmailTransport transport,
        [FromServices] ISmtpRuntimeConfigStore? runtimeConfig = null,
        CancellationToken ct = default)
    {
        var options = ResolveOptions(runtimeConfig);
        if (!options.IsConfigured)
        {
            TempData["ErrorMessage"] = "SMTP chưa được cấu hình. Vui lòng nhập Gmail + App Password ở thẻ Cấu hình nhanh Gmail SMTP bên dưới và bấm Lưu.";
            return RedirectToAction(nameof(Index));
        }

        var targetRaw = string.IsNullOrWhiteSpace(toEmail) ? options.ResolveFromAddress() : toEmail.Trim();
        if (!System.Net.Mail.MailAddress.TryCreate(targetRaw, out var parsedAddress))
        {
            TempData["ErrorMessage"] = "Địa chỉ email nhận thử không hợp lệ.";
            return RedirectToAction(nameof(Index));
        }

        var payload = new EmailMessagePayload(
            ToEmail: parsedAddress.Address,
            ToName: "Người dùng Nhà Tốt",
            Subject: "[Nhà Tốt] Kiểm tra kết nối gửi Gmail SMTP tự động",
            BodyHtml: "<p>Xin chào,</p><p>Đây là email kiểm tra từ hệ thống <strong>Nhà Tốt</strong>. Kết nối SMTP đã sẵn sàng gửi thông báo tự động cho chiều người mua (Bẫy Giá) và người bán (Tin đăng).</p>",
            MessageId: $"<nt-test-{Guid.NewGuid():N}@nhatot.local>");

        var result = await transport.SendAsync(payload, options, ct);
        if (result.Outcome == SmtpSendOutcome.Sent)
        {
            var smtpMsg = string.IsNullOrWhiteSpace(result.SmtpResponse) ? "250 OK" : result.SmtpResponse.Trim();
            TempData["SuccessMessage"] = $"Đã gửi email kiểm tra thành công tới {parsedAddress.Address} ({smtpMsg}).";
        }
        else
        {
            var errDetail = SmtpEmailTransport.RedactSecrets(
                result.ErrorMessage ?? result.SmtpResponse ?? result.Outcome.ToString(),
                options,
                500);
            TempData["ErrorMessage"] = $"Gửi email kiểm tra thất bại ({result.Outcome}): {errDetail}";
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSmtpSettings(
        string? host,
        int? port,
        string? securityMode,
        string? fromAddress,
        string? fromName,
        string? password,
        [FromServices] ISmtpRuntimeConfigStore runtimeConfig,
        CancellationToken ct = default)
    {
        var result = await runtimeConfig.SaveAsync(
            new SmtpRuntimeSaveRequest(host, port, securityMode, fromAddress, fromName, fromAddress, password),
            ct);
        TempData[result.Success ? "SuccessMessage" : "ErrorMessage"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ClearSmtpSettings(
        [FromServices] ISmtpRuntimeConfigStore runtimeConfig,
        CancellationToken ct = default)
    {
        await runtimeConfig.ClearAsync(ct);
        TempData["SuccessMessage"] = "Đã xóa cấu hình SMTP lưu tại App_Data/smtp_settings.json.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelPlaceholderPending(CancellationToken ct = default)
    {
        var candidates = await db.EmailOutboxes
            .Where(x => x.Status == EmailOutboxService.StatusPending || x.Status == EmailOutboxService.StatusProcessing)
            .ToListAsync(ct);

        var cancelledCount = 0;
        foreach (var row in candidates)
        {
            if (!EmailOutboxService.IsPlaceholderEmailDomain(row.RecipientEmail))
            {
                continue;
            }

            row.Status = EmailOutboxService.StatusCancelled;
            row.LockedBy = null;
            row.LockedAtUtc = null;
            row.NextAttemptAtUtc = null;
            row.LastError = "Admin hủy hàng loạt email gửi tới domain giả/mẫu.";
            cancelledCount++;
        }

        if (cancelledCount > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        TempData["SuccessMessage"] = $"Đã hủy {cancelledCount} bản ghi EmailOutbox đang chờ gửi tới email mẫu/domain giả.";
        return RedirectToAction(nameof(Index));
    }

    private SmtpOptions ResolveOptions(ISmtpRuntimeConfigStore? runtimeConfig) =>
        runtimeConfig is not null ? runtimeConfig.ResolveEffectiveOptions(smtpSettings.Value) : smtpSettings.Value;

    private static string NormalizeStatusFilter(string? status)
    {
        var s = (status ?? "ALL").Trim().ToUpperInvariant();
        return s is "ALL"
            or EmailOutboxService.StatusPending
            or EmailOutboxService.StatusProcessing
            or EmailOutboxService.StatusSent
            or EmailOutboxService.StatusFailed
            or EmailOutboxService.StatusNeedsReconciliation
            or EmailOutboxService.StatusCancelled
            ? s
            : "ALL";
    }

    private static string NormalizeRecipientTypeFilter(string? recipientType)
    {
        var t = (recipientType ?? "ALL").Trim().ToUpperInvariant();
        return t is "ALL" or "BUYER" or "SELLER" ? t : "ALL";
    }

    private static string BuildAdminNote(string prefix, string? note, SmtpOptions options)
    {
        var raw = string.IsNullOrWhiteSpace(note) ? prefix : $"{prefix} — {note.Trim()}";
        return SmtpEmailTransport.RedactSecrets(raw, options, 1000);
    }

    private static string MaskHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return "Chưa cấu hình";
        }
        return host.Trim();
    }

    private static string DescribeTlsMode(SmtpOptions options)
    {
        if (!options.IsConfigured)
        {
            return "Chưa cấu hình";
        }
        if (options.Port == 465 || (options.UseTls && !options.UseStartTls))
        {
            return "Implicit TLS";
        }
        if (options.UseStartTls)
        {
            return "STARTTLS";
        }
        return SmtpOptions.IsLoopbackHost(options.Host) ? "Plain TCP (Loopback)" : "Plain TCP";
    }
}
