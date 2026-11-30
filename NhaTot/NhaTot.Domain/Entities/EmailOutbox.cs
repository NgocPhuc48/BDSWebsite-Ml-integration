using System;

namespace NhaTot.Domain.Entities;

public partial class EmailOutbox
{
    public long Id { get; set; }

    public long MatchResultId { get; set; }

    public string IdempotencyKey { get; set; } = "";

    public string RecipientType { get; set; } = "BUYER";

    public long RecipientUserId { get; set; }

    public string RecipientEmail { get; set; } = "";

    public string Subject { get; set; } = "";

    public string BodyHtml { get; set; } = "";

    public string MessageId { get; set; } = "";

    public string Status { get; set; } = "PENDING";

    public int AttemptCount { get; set; }

    public int MaxAttempts { get; set; } = 5;

    public DateTime? NextAttemptAtUtc { get; set; }

    public string? LockedBy { get; set; }

    public DateTime? LockedAtUtc { get; set; }

    public DateTime? SmtpAcceptedAtUtc { get; set; }

    public string? LastError { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? SentAtUtc { get; set; }

    public virtual MatchResult MatchResultNavigation { get; set; } = null!;

    public virtual NguoiDung RecipientUserNavigation { get; set; } = null!;
}
