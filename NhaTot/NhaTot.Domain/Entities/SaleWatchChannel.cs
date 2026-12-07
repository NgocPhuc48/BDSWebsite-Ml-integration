namespace NhaTot.Domain.Entities;

public sealed class SaleWatchChannel
{
    public long Id { get; set; }
    public long OwnerUserId { get; set; }
    public string ChannelName { get; set; } = string.Empty;
    public string Platform { get; set; } = "FACEBOOK";
    public string ChannelUrl { get; set; } = string.Empty;
    public string WatchMode { get; set; } = "BOTH"; // COMMENTS | POSTS | BOTH
    public string? Keywords { get; set; }
    public int IntervalMinutes { get; set; } = 60;
    public int MaxPostsPerScan { get; set; } = 10;
    public bool IsActive { get; set; } = true;
    public bool NotifyByEmail { get; set; } = true;
    public DateTime? LastScanAtUtc { get; set; }
    public DateTime? NextScanAtUtc { get; set; }
    public string? LastStatus { get; set; }
    public string? LastSummary { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public NguoiDung? OwnerUserNavigation { get; set; }
}
