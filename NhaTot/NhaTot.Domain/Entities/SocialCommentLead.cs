namespace NhaTot.Domain.Entities;

public sealed class SocialCommentLead
{
    public long Id { get; set; }
    public long? ChannelId { get; set; }
    public long OwnerUserId { get; set; }
    public string SourcePlatform { get; set; } = "FACEBOOK";
    public string CaptureMethod { get; set; } = "PLAYWRIGHT"; // PLAYWRIGHT | EXTENSION
    public string PostUrl { get; set; } = string.Empty;
    public string? PostTitle { get; set; }
    public string CommenterName { get; set; } = string.Empty;
    public string? CommenterUid { get; set; }
    public string? CommenterProfileUrl { get; set; }
    public string CommentText { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public decimal IntentScore { get; set; }
    public string? IntentReasons { get; set; }
    public string DedupeHash { get; set; } = string.Empty;
    public string Status { get; set; } = "NEW"; // NEW | CONTACTED | IGNORED
    public string? Notes { get; set; }
    public DateTime? ViewingAtUtc { get; set; }
    public decimal? CommissionPercent { get; set; }
    public decimal? EstimatedDealValueVnd { get; set; }
    public DateTime? LastContactedAtUtc { get; set; }
    public DateTime? NotifiedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public SaleWatchChannel? ChannelNavigation { get; set; }
    public NguoiDung? OwnerUserNavigation { get; set; }
}
