using System;
using System.Collections.Generic;

namespace NhaTot.Web.Areas.Admin.Models;

public sealed class AdminEmailDeliveryViewModel
{
    public string FilterStatus { get; set; } = "ALL";
    public string FilterRecipientType { get; set; } = "ALL";
    public string SearchQuery { get; set; } = string.Empty;
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
    public int TotalFilteredCount { get; set; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(TotalFilteredCount / (double)Math.Max(1, PageSize)));

    // Summary stats
    public int TotalCount { get; set; }
    public int PendingCount { get; set; }
    public int ProcessingCount { get; set; }
    public int SentCount { get; set; }
    public int FailedCount { get; set; }
    public int NeedsReconciliationCount { get; set; }
    public int CancelledCount { get; set; }
    public int WithinSlaCount { get; set; }

    // Masked SMTP diagnostics (never expose Username, Password, or connection strings)
    public bool SmtpConfigured { get; set; }
    public string SmtpHostMasked { get; set; } = "Chưa cấu hình";
    public int SmtpPort { get; set; }
    public string SmtpTlsMode { get; set; } = "Chưa cấu hình";
    public string SmtpFromAddress { get; set; } = "—";
    public bool SmtpAuthEnabled { get; set; }
    public bool SmtpFromRuntimeStore { get; set; }
    public string SmtpFromName { get; set; } = "Nhà Tốt";
    public string SmtpHostInput { get; set; } = "smtp.gmail.com";

    public List<AdminEmailDeliveryItemDto> Items { get; set; } = new();
}

public sealed class AdminEmailDeliveryItemDto
{
    public long Id { get; set; }
    public long MatchResultId { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;
    public string RecipientType { get; set; } = "BUYER";
    public long RecipientUserId { get; set; }
    public string RecipientEmail { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string MessageId { get; set; } = string.Empty;
    public string Status { get; set; } = "PENDING";
    public int AttemptCount { get; set; }
    public int MaxAttempts { get; set; }
    public DateTime? NextAttemptAtUtc { get; set; }
    public string? LockedBy { get; set; }
    public DateTime? LockedAtUtc { get; set; }
    public string? LastErrorMasked { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? SmtpAcceptedAtUtc { get; set; }
    public DateTime? SentAtUtc { get; set; }

    // Match lifecycle timestamps
    public DateTime? SourceReceivedAtUtc { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public DateTime? MatchCreatedAtUtc { get; set; }
    public string? TargetUrl { get; set; }
    public string? SourceUrl { get; set; }

    public double? DeliverySlaSeconds
    {
        get
        {
            var sent = SentAtUtc ?? SmtpAcceptedAtUtc;
            var baseline = ApprovedAtUtc ?? MatchCreatedAtUtc ?? CreatedAtUtc;
            if (!sent.HasValue)
            {
                return null;
            }
            return Math.Max(0, (sent.Value - baseline).TotalSeconds);
        }
    }

    public bool? IsWithinTenMinuteSla =>
        DeliverySlaSeconds.HasValue ? DeliverySlaSeconds.Value <= 600.0 : null;
}
