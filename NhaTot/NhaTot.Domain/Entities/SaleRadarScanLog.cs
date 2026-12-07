namespace NhaTot.Domain.Entities;

public sealed class SaleRadarScanLog
{
    public long Id { get; set; }
    public long OwnerUserId { get; set; }
    public long? ChannelId { get; set; }
    public string TriggerType { get; set; } = "MANUAL"; // MANUAL | SCHEDULED | EXTENSION | BAYGIA_CUSTOM
    public string Status { get; set; } = "COMPLETED";
    public int PostsScanned { get; set; }
    public int CommentsDiscovered { get; set; }
    public int LeadsInserted { get; set; }
    public int DuplicateCount { get; set; }
    public int FilteredOutCount { get; set; }
    public string? Summary { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public SaleWatchChannel? ChannelNavigation { get; set; }
    public NguoiDung? OwnerUserNavigation { get; set; }
}
