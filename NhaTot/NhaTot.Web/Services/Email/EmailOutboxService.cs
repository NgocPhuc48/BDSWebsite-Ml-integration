using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NhaTot.Domain.Entities;
using NhaTot.Web.Services.Contracts;

namespace NhaTot.Web.Services.Email;

public sealed class EmailOutboxService(
    NhaTotDbContext db,
    IOptions<SmtpOptions> settings,
    ISmtpEmailTransport transport,
    ILogger<EmailOutboxService> logger,
    ISmtpRuntimeConfigStore? runtimeConfig = null) : IEmailOutboxService
{
    public const string StatusPending = "PENDING";
    public const string StatusProcessing = "PROCESSING";
    public const string StatusSent = "SENT";
    public const string StatusFailed = "FAILED";
    public const string StatusNeedsReconciliation = "NEEDS_RECONCILIATION";
    public const string StatusCancelled = "CANCELLED";

    public async Task<EmailEnqueueResult> EnqueueMatchEmailAsync(
        MatchResult match,
        string recipientEmail,
        string subject,
        string bodyHtml,
        CancellationToken ct = default)
    {
        var key = $"{match.DedupeKey}:email";
        if (key.Length > 200)
        {
            key = key[..200];
        }

        var existing = await db.EmailOutboxes
            .AsNoTracking()
            .SingleOrDefaultAsync(m => m.IdempotencyKey == key, ct);
        if (existing is not null)
        {
            return new EmailEnqueueResult(existing.Id, false, key, existing.MessageId, existing.Status);
        }

        var options = ResolveOptions();
        var messageId = ComputeDeterministicMessageId(match.Id, key, options.ResolveFromAddress());
        var row = new EmailOutbox
        {
            MatchResultId = match.Id,
            IdempotencyKey = key,
            RecipientType = string.IsNullOrWhiteSpace(match.RecipientType) ? "BUYER" : match.RecipientType.Trim(),
            RecipientUserId = match.RecipientUserId,
            RecipientEmail = recipientEmail.Trim(),
            Subject = subject.Length > 500 ? subject[..500] : subject,
            BodyHtml = bodyHtml,
            MessageId = messageId,
            Status = StatusPending,
            AttemptCount = 0,
            MaxAttempts = Math.Max(1, options.MaxAttempts),
            CreatedAtUtc = DateTime.UtcNow
        };

        db.EmailOutboxes.Add(row);

        try
        {
            await db.SaveChangesAsync(ct);
            return new EmailEnqueueResult(row.Id, true, key, row.MessageId, row.Status);
        }
        catch (DbUpdateException) when (db.Database.CurrentTransaction == null)
        {
            db.Entry(row).State = EntityState.Detached;
            var winner = await db.EmailOutboxes
                .AsNoTracking()
                .SingleOrDefaultAsync(m => m.IdempotencyKey == key, ct);
            if (winner is not null)
            {
                return new EmailEnqueueResult(winner.Id, false, key, winner.MessageId, winner.Status);
            }
            throw;
        }
    }

    public async Task<int> DispatchPendingAsync(CancellationToken ct = default)
    {
        var options = ResolveOptions();
        if (!options.IsConfigured)
        {
            return 0;
        }

        var now = DateTime.UtcNow;
        var lockTimeoutSeconds = Math.Max(60, Math.Max(options.LockTimeoutSeconds, options.TimeoutSeconds + 30));
        var staleCutoff = now.AddSeconds(-lockTimeoutSeconds);

        // Recover stale PROCESSING locks into NEEDS_RECONCILIATION so ambiguous crashes never double-send.
        await db.EmailOutboxes
            .Where(m => m.Status == StatusProcessing && (m.LockedAtUtc == null || m.LockedAtUtc < staleCutoff))
            .ExecuteUpdateAsync(u => u
                .SetProperty(m => m.Status, StatusNeedsReconciliation)
                .SetProperty(m => m.LockedBy, (string?)null)
                .SetProperty(m => m.LockedAtUtc, (DateTime?)null)
                .SetProperty(m => m.NextAttemptAtUtc, (DateTime?)null)
                .SetProperty(m => m.LastError, "Worker lock expired while PROCESSING; manual reconciliation required."), ct);

        var candidateIds = await db.EmailOutboxes
            .AsNoTracking()
            .Where(m => m.Status == StatusPending
                && m.AttemptCount < m.MaxAttempts
                && (m.NextAttemptAtUtc == null || m.NextAttemptAtUtc <= now))
            .OrderBy(m => m.Id)
            .Select(m => m.Id)
            .Take(30)
            .ToListAsync(ct);

        if (candidateIds.Count == 0)
        {
            return 0;
        }

        var workerId = BuildWorkerId();
        var sentCount = 0;

        foreach (var id in candidateIds)
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            var claimNow = DateTime.UtcNow;
            var claimed = await db.EmailOutboxes
                .Where(m => m.Id == id
                    && m.Status == StatusPending
                    && m.AttemptCount < m.MaxAttempts
                    && (m.NextAttemptAtUtc == null || m.NextAttemptAtUtc <= claimNow))
                .ExecuteUpdateAsync(u => u
                    .SetProperty(m => m.Status, StatusProcessing)
                    .SetProperty(m => m.LockedBy, workerId)
                    .SetProperty(m => m.LockedAtUtc, claimNow), ct);

            if (claimed == 0)
            {
                continue;
            }

            // Detach any previously-tracked instance (e.g. from same-scope EnqueueMatchEmailAsync)
            // so EF Core loads the post-ExecuteUpdateAsync LockedBy/LockedAtUtc/Status values cleanly.
            var staleTracked = db.ChangeTracker.Entries<EmailOutbox>().FirstOrDefault(e => e.Entity.Id == id);
            if (staleTracked is not null)
            {
                staleTracked.State = EntityState.Detached;
            }

            var row = await db.EmailOutboxes
                .SingleAsync(m => m.Id == id, CancellationToken.None);

            var eligibilityRow = await db.EmailOutboxes
                .AsNoTracking()
                .Include(m => m.RecipientUserNavigation)
                .Include(m => m.MatchResultNavigation)
                    .ThenInclude(mr => mr.TargetNavigation)
                .Include(m => m.MatchResultNavigation)
                    .ThenInclude(mr => mr.ListingNavigation)
                .Include(m => m.MatchResultNavigation)
                    .ThenInclude(mr => mr.SourceDataNavigation)
                .Include(m => m.MatchResultNavigation)
                    .ThenInclude(mr => mr.LeadNavigation)
                        .ThenInclude(l => l!.MaDuLieuNavigation)
                .SingleAsync(m => m.Id == id, CancellationToken.None);

            if (string.IsNullOrWhiteSpace(row.MessageId))
            {
                row.MessageId = ComputeDeterministicMessageId(row.MatchResultId, row.IdempotencyKey, options.ResolveFromAddress());
            }

            var (eligible, cancelReason) = EvaluatePreSendEligibility(eligibilityRow, options);
            if (!eligible)
            {
                row.Status = StatusCancelled;
                row.LockedBy = null;
                row.LockedAtUtc = null;
                row.NextAttemptAtUtc = null;
                row.LastError = Truncate(cancelReason, 1000);
                await db.SaveChangesAsync(CancellationToken.None);
                continue;
            }

            if (ct.IsCancellationRequested)
            {
                row.Status = StatusPending;
                row.LockedBy = null;
                row.LockedAtUtc = null;
                await db.SaveChangesAsync(CancellationToken.None);
                break;
            }

            var isExternalSmtp = !SmtpOptions.IsLoopbackHost(options.Host);
            if (isExternalSmtp && options.DailyMaxEmailsPerRecipient > 0)
            {
                var windowStart = DateTime.UtcNow.AddHours(-24);
                var recipientNormalized = row.RecipientEmail.Trim();
                var sentLast24h = await db.EmailOutboxes
                    .AsNoTracking()
                    .CountAsync(m => m.Status == StatusSent
                        && m.RecipientEmail == recipientNormalized
                        && m.SentAtUtc != null
                        && m.SentAtUtc >= windowStart, CancellationToken.None);
                if (sentLast24h >= options.DailyMaxEmailsPerRecipient)
                {
                    row.Status = StatusPending;
                    row.LockedBy = null;
                    row.LockedAtUtc = null;
                    row.NextAttemptAtUtc = DateTime.UtcNow.AddHours(6);
                    row.LastError = $"Deferred: reached daily cap ({options.DailyMaxEmailsPerRecipient} emails/24h) for recipient.";
                    await db.SaveChangesAsync(CancellationToken.None);
                    continue;
                }
            }

            // Persist AttemptCount and MessageId before opening SMTP connection.
            row.AttemptCount += 1;
            await db.SaveChangesAsync(CancellationToken.None);

            var payload = new EmailMessagePayload(
                row.RecipientEmail.Trim(),
                eligibilityRow.RecipientUserNavigation?.HoTen,
                row.Subject,
                row.BodyHtml,
                row.MessageId);

            var result = await transport.SendAsync(payload, options, ct);
            var hitAuthThrottle = false;

            switch (result.Outcome)
            {
                case SmtpSendOutcome.Sent:
                    row.Status = StatusSent;
                    var acceptedAt = result.AcceptedAtUtc ?? DateTime.UtcNow;
                    row.SmtpAcceptedAtUtc = acceptedAt;
                    row.SentAtUtc = acceptedAt;
                    row.NextAttemptAtUtc = null;
                    row.LastError = null;
                    sentCount++;
                    break;

                case SmtpSendOutcome.AmbiguousDisconnect:
                    row.Status = StatusNeedsReconciliation;
                    row.NextAttemptAtUtc = null;
                    row.LastError = SanitizeError(
                        result.ErrorMessage ?? "Connection lost after DATA terminator before SMTP 250 OK.",
                        options);
                    logger.LogWarning("EmailOutbox #{OutboxId} entered NEEDS_RECONCILIATION: {Reason}", row.Id, row.LastError);
                    break;

                case SmtpSendOutcome.TransientFailure when row.AttemptCount < row.MaxAttempts:
                    row.Status = StatusPending;
                    hitAuthThrottle = IsAuthThrottleError(result.ErrorMessage);
                    var delaySec = hitAuthThrottle
                        ? Math.Max(900, ComputeBackoffSeconds(options.BaseRetryDelaySeconds, row.AttemptCount))
                        : ComputeBackoffSeconds(options.BaseRetryDelaySeconds, row.AttemptCount);
                    row.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(delaySec);
                    row.LastError = SanitizeError(
                        result.ErrorMessage ?? "Transient SMTP failure; scheduled for retry.",
                        options);
                    logger.LogWarning(
                        "EmailOutbox #{OutboxId} transient failure on attempt {Attempt}/{Max}; retry in {Delay}s.",
                        row.Id,
                        row.AttemptCount,
                        row.MaxAttempts,
                        delaySec);
                    break;

                default:
                    row.Status = StatusFailed;
                    hitAuthThrottle = IsAuthThrottleError(result.ErrorMessage);
                    row.NextAttemptAtUtc = null;
                    row.LastError = SanitizeError(
                        result.ErrorMessage ?? "Permanent SMTP failure.",
                        options);
                    logger.LogWarning(
                        "EmailOutbox #{OutboxId} marked FAILED on attempt {Attempt}/{Max}: {Reason}",
                        row.Id,
                        row.AttemptCount,
                        row.MaxAttempts,
                        row.LastError);
                    break;
            }

            row.LockedBy = null;
            row.LockedAtUtc = null;
            await db.SaveChangesAsync(CancellationToken.None);

            if (hitAuthThrottle)
            {
                logger.LogWarning("Pausing remaining email batch dispatch because SMTP authentication/rate-limit failed.");
                break;
            }
        }

        return sentCount;
    }

    public static string ComputeDeterministicMessageId(long matchId, string idempotencyKey, string? fromAddress)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(idempotencyKey));
        var hex32 = Convert.ToHexString(hash)[..32].ToLowerInvariant();
        var domain = ResolveSenderDomain(fromAddress);
        var id = $"<nt-{matchId}-{hex32}@{domain}>";
        return id.Length <= 255 ? id : id[..255];
    }

    internal static int ComputeBackoffSeconds(int baseRetryDelaySeconds, int attemptCount)
    {
        var baseDelay = Math.Max(1, baseRetryDelaySeconds);
        var exponent = Math.Clamp(attemptCount - 1, 0, 6);
        return Math.Min(300, baseDelay * (1 << exponent));
    }

    internal static bool IsPlaceholderEmailDomain(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return true;
        }

        var trimmed = email.Trim();
        var at = trimmed.LastIndexOf('@');
        if (at < 0 || at + 1 >= trimmed.Length)
        {
            return true;
        }

        var domain = trimmed[(at + 1)..].Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(domain))
        {
            return true;
        }

        if (domain is "nhatot.vn" or "nhatot.local" or "example.com" or "example.org" or "example.net" or "localhost" or "test.local")
        {
            return true;
        }

        return domain.EndsWith(".local", StringComparison.Ordinal)
            || domain.EndsWith(".invalid", StringComparison.Ordinal)
            || domain.EndsWith(".test", StringComparison.Ordinal)
            || domain.EndsWith(".example", StringComparison.Ordinal);
    }

    private static bool IsAuthThrottleError(string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(errorMessage))
        {
            return false;
        }

        return errorMessage.Contains("SMTP authentication failed", StringComparison.OrdinalIgnoreCase)
            || errorMessage.Contains("454 ", StringComparison.OrdinalIgnoreCase)
            || errorMessage.Contains("535 ", StringComparison.OrdinalIgnoreCase);
    }

    private static (bool Eligible, string Reason) EvaluatePreSendEligibility(EmailOutbox row, SmtpOptions options)
    {
        var user = row.RecipientUserNavigation;
        if (user is null)
        {
            return (false, "Cancelled at pre-send check: recipient user not found.");
        }

        if (!string.Equals(user.TrangThai?.Trim(), "ACTIVE", StringComparison.OrdinalIgnoreCase))
        {
            return (false, "Cancelled at pre-send check: recipient account is not ACTIVE.");
        }

        if (!user.EmailNotificationsEnabled)
        {
            return (false, "Cancelled at pre-send check: recipient email notifications disabled.");
        }

        if (string.IsNullOrWhiteSpace(user.Email)
            || string.IsNullOrWhiteSpace(row.RecipientEmail)
            || !string.Equals(user.Email.Trim(), row.RecipientEmail.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return (false, "Cancelled at pre-send check: recipient email mismatch or missing.");
        }

        if (!SmtpOptions.IsLoopbackHost(options.Host) && IsPlaceholderEmailDomain(row.RecipientEmail))
        {
            return (false, "Cancelled at pre-send check: placeholder/non-routable recipient domain blocked for external SMTP.");
        }

        var match = row.MatchResultNavigation;
        if (match is null)
        {
            return (false, "Cancelled at pre-send check: match record not found.");
        }

        var now = DateTime.Now;
        var listing = match.ListingNavigation;
        var sourceData = match.SourceDataNavigation;

        if (string.Equals(row.RecipientType, "BUYER", StringComparison.Ordinal))
        {
            var target = match.TargetNavigation;
            if (target is null || target.MaNguoiDung != row.RecipientUserId)
            {
                return (false, "Cancelled at pre-send check: buyer target missing or ownership mismatch.");
            }

            if (!target.EmailNotificationsEnabled)
            {
                return (false, "Cancelled at pre-send check: target email notifications disabled.");
            }

            if (target.TrangThai is not ("DANG_THEO_DOI" or "ACTIVE"))
            {
                return (false, "Cancelled at pre-send check: buyer target is not active.");
            }

            if (target.NgayHetHan.HasValue && target.NgayHetHan.Value <= now)
            {
                return (false, "Cancelled at pre-send check: buyer target expired.");
            }

            if (match.ListingId is null && match.SourceDataId is null)
            {
                return (false, "Cancelled at pre-send check: buyer match has no listing or crawl source.");
            }

            if (match.ListingId is not null)
            {
                if (listing is null
                    || !string.Equals(listing.TrangThai, "APPROVED", StringComparison.Ordinal)
                    || listing.ClosedAtUtc is not null
                    || (listing.NgayHetHan.HasValue && listing.NgayHetHan.Value <= now))
                {
                    return (false, "Cancelled at pre-send check: matched listing is no longer active/approved.");
                }
            }

            if (match.SourceDataId is not null)
            {
                if (sourceData is null
                    || !string.Equals(sourceData.TrangThaiXuLy, "APPROVED", StringComparison.Ordinal)
                    || !string.Equals(sourceData.LoaiNoiDungDaDuyet, "OFFER", StringComparison.Ordinal))
                {
                    return (false, "Cancelled at pre-send check: matched crawl item is no longer APPROVED OFFER.");
                }
            }

            return (true, string.Empty);
        }

        if (string.Equals(row.RecipientType, "SELLER", StringComparison.Ordinal))
        {
            if (listing is null || listing.MaNguoiDang != row.RecipientUserId)
            {
                return (false, "Cancelled at pre-send check: seller listing missing or ownership mismatch.");
            }

            if (!listing.ReceiveDemandNotifications)
            {
                return (false, "Cancelled at pre-send check: seller disabled demand notifications.");
            }

            if (!string.Equals(listing.TrangThai, "APPROVED", StringComparison.Ordinal)
                || listing.ClosedAtUtc is not null
                || (listing.NgayHetHan.HasValue && listing.NgayHetHan.Value <= now))
            {
                return (false, "Cancelled at pre-send check: seller listing is closed, expired, or not approved.");
            }

            var lead = match.LeadNavigation;
            if (lead is null || !string.Equals(lead.ApprovalStatus, "APPROVED", StringComparison.Ordinal))
            {
                return (false, "Cancelled at pre-send check: demand lead is not APPROVED.");
            }

            if (lead.MaDuLieu is not null)
            {
                var leadRaw = lead.MaDuLieuNavigation;
                if (leadRaw is null
                    || !string.Equals(leadRaw.TrangThaiXuLy, "APPROVED", StringComparison.Ordinal)
                    || !string.Equals(leadRaw.LoaiNoiDungDaDuyet, "DEMAND", StringComparison.Ordinal))
                {
                    return (false, "Cancelled at pre-send check: source demand item is no longer APPROVED DEMAND.");
                }
            }

            return (true, string.Empty);
        }

        return (false, "Cancelled at pre-send check: unsupported recipient type.");
    }

    private static string ResolveSenderDomain(string? fromAddress)
    {
        if (!string.IsNullOrWhiteSpace(fromAddress))
        {
            var at = fromAddress.IndexOf('@');
            if (at >= 0 && at + 1 < fromAddress.Length)
            {
                var candidate = fromAddress[(at + 1)..].Trim().ToLowerInvariant();
                if (!string.IsNullOrWhiteSpace(candidate)
                    && candidate.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '.' or '-'))
                {
                    return candidate;
                }
            }
        }
        return "nhatot.local";
    }

    private static string BuildWorkerId()
    {
        var raw = $"{Environment.MachineName}:{Environment.ProcessId}:{Guid.NewGuid():N}"[..];
        return raw.Length <= 100 ? raw : raw[..100];
    }

    private SmtpOptions ResolveOptions() =>
        runtimeConfig is not null ? runtimeConfig.ResolveEffectiveOptions(settings.Value) : settings.Value;

    private static string SanitizeError(string message, SmtpOptions options) =>
        SmtpEmailTransport.RedactSecrets(message, options, 1000);

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
